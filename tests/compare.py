"""Compare both runs of the same SmartLedger synthetic suite, including fallbacks."""
import json
import statistics
from pathlib import Path


def read(path, mode):
    data = json.loads(Path(path).read_text(encoding="utf-8"))
    if data["mode"] != mode:
        raise ValueError("Unexpected experiment mode")
    return data


def scores(data):
    queries = [q for q in data["questions"] if len(q["expected"]) == 4]
    guards = [q for q in data["questions"] if len(q["expected"]) == 1]
    accepted = [q for q in queries if q["reply"]["source"] == "deepseek" and q["reply"]["status"] == "ok"]

    def intent_ok(q):
        result = q["reply"]["result"]
        # The fixed single-month questions all use November or December 2026.
        month = "2026-11" if "11月" in q["question"] else "2026-12"
        return bool(result and result["month"] == month and q["expected"][:3] == q["actual"][:3])

    c = data["classification"]
    return {
        "classificationStatus": c["status"],
        "correct": sum(r["expected"] == r["actual"] for r in c["rows"]),
        "covered": sum(r["actual"] is not None for r in c["rows"]),
        "nLabels": len(c["rows"]),
        "confirmMs": c.get("confirmMs"),
        "nQueries": len(queries),
        "modelAccepted": len(accepted),
        "modelIntentCorrect": sum(map(intent_ok, accepted)),
        "degraded": sum(q["reply"]["status"] == "degraded" for q in queries),
        "intentCorrect": sum(map(intent_ok, queries)),
        "amountCorrect": sum(q["actual"][-1] == q["expected"][-1] for q in queries),
        "guardCorrect": sum(q["expected"] == q["actual"] for q in guards),
        "nGuards": len(guards),
        "medianQueryMs": statistics.median(q["ms"] for q in queries),
        "meanQueryMs": round(statistics.mean(q["ms"] for q in queries), 2),
        "medianModelPathMs": statistics.median(q["ms"] for q in accepted) if accepted else None,
    }


if __name__ == "__main__":
    baseline = read("offline-results.json", "offline")
    treatment = read("live-results.json", "deepseek-enabled")
    def cases(d):
        return ([(q["user"], q["question"], q["expected"]) for q in d["questions"]],
                [(r["text"], r["expected"]) for r in d["classification"]["rows"]])
    if cases(baseline) != cases(treatment):
        raise SystemExit("Cannot compare runs with different test cases.")
    output = {"offline": scores(baseline), "live": scores(treatment)}
    print(json.dumps(output, indent=2))
    if not output["live"]["modelAccepted"] or output["live"]["classificationStatus"] not in ("deepseek", "partial"):
        raise SystemExit("Incomplete live evidence. Do not report fallback performance as DeepSeek results.")
