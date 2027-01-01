"""Run against an isolated ASP.NET process and a fresh disposable SQLite file."""
import argparse
from contextlib import closing
import csv
import io
import json
import os
import sqlite3
import subprocess
import tempfile
import time
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from urllib.error import HTTPError
from urllib.request import Request, urlopen

ROOT = Path(__file__).resolve().parents[1]
SAMPLES = ROOT / "samples"
parser = argparse.ArgumentParser()
parser.add_argument("--live", action="store_true", help="send synthetic questions and descriptions to DeepSeek")
parser.add_argument("--save", type=Path)
args = parser.parse_args()
report = {"mode": "deepseek-enabled" if args.live else "offline", "checks": [], "questions": []}
tokens = {}


def check(name, actual, expected):
    report["checks"].append({"case": name, "expected": expected, "actual": actual})
    if actual != expected:
        raise AssertionError(f"{name}: {actual!r} != {expected!r}")


def api(path, who="admin", body=None, method=None, status=200):
    headers = {}
    if who:
        headers["Authorization"] = "Bearer " + tokens[who]
    if isinstance(body, bytes):
        headers["Content-Type"] = "multipart/form-data; boundary=LedgerBoundary"
    elif body is not None:
        headers["Content-Type"] = "application/json"
        body = json.dumps(body).encode()
    request = Request(base + "/api/" + path, body, headers, method=method)
    try:
        with urlopen(request, timeout=25) as resp:
            code, data = resp.status, resp.read()
    except HTTPError as e:
        code, data = e.code, e.read()
    if code != status and status is not None:
        raise AssertionError(f"{path} HTTP {code}, expected {status}: {data[:300]!r}")
    result = json.loads(data)
    if code >= 400 and not (result.get("code") and result.get("message")):
        raise AssertionError(f"invalid error response: {result}")
    return result if status is not None else code


def preview(data, who="admin", status=200, account_id=None):
    body = (f'--LedgerBoundary\r\nContent-Disposition: form-data; name="accountId"\r\n\r\n{account_id or account}\r\n'
            '--LedgerBoundary\r\nContent-Disposition: form-data; name="file"; filename="data.csv"\r\n'
            'Content-Type: text/csv\r\n\r\n').encode() + data + b"\r\n--LedgerBoundary--\r\n"
    return api("imports/preview", who, body, status=status)


def confirm(batch, keep, who="admin", status=200):
    return api("imports/" + batch["importId"] + "/confirm", who, {"keepRowIds": keep}, status=status)


def check_membership(db):
    invitations = "family/invitations"
    register = "auth/register"
    password = "TestOnly8!"
    def signup(username, **extra):
        return dict(username=username, name="小明", password=password, **extra)

    def create(who, **extra):
        session = api(register, None, signup(who, **extra))
        tokens[who] = session["token"]
        check(who + " session", api("auth/me", who), session["user"])
        return session["user"]

    def issue(who="owner"):
        return api(invitations, who, method="POST")

    for field, value in [("username", "x."), ("password", "short"), ("name", " "), ("familyName", "名"*25), ("inviteCode", " ")]:
        check("invalid " + field, api(register, None, {**signup("bad"), field:value}, status=400)["code"], "invalid_input")
    owner = create("owner", familyName="小家")
    check("new administrator", [owner["role"], owner["familyName"]], ["admin", "小家"])
    check("independent home", owner["familyId"] != api("auth/me")["familyId"], True)
    check("default account", [a["name"] for a in api("accounts","owner")], ["日常账户"])
    check("login normalized", api("auth/login", None, {"username":" OWNER ","password":password})["user"], owner)
    check("guest invitation", api(invitations, None, status=401)["code"], "unauthorized")
    check("empty invitations", api(invitations,"owner"), [])
    expired = issue()
    with closing(sqlite3.connect(db)) as conn:
        check("password not stored verbatim", conn.execute("SELECT PasswordHash FROM Users WHERE Username='owner'").fetchone()[0] != password, True)
        conn.execute("UPDATE Invitations SET ExpiresUtc='2001-01-01 00:00:00' WHERE Code=?", (expired["code"],))
        conn.commit()
    check("expired hidden", api(invitations,"owner"), [])
    check("expired rejected", api(register,None,signup("guest",inviteCode=expired["code"]),status=400)["code"],"invalid_invite")
    old = issue()
    ticket = issue()
    check("only latest valid", api(invitations,"owner") == [ticket], True)
    check("code format and UTC", len(ticket["code"]) == 8 and ticket["expiresUtc"].endswith("Z"), True)
    check("replaced code",api(register,None,signup("guest",inviteCode=old["code"]),status=400)["code"],"invalid_invite")
    url = invitations + "/" + ticket["id"]
    check("other family revoke", api(url,method="DELETE",status=404)["code"],"not_found")
    check("revoke", api(url,"owner",method="DELETE")["revoked"], True)
    check("revoked code",api(register,None,signup("guest",inviteCode=ticket["code"]),status=400)["code"],"invalid_invite")
    code = issue()["code"]
    check("ambiguous home",api(register,None,signup("guest",inviteCode=code,familyName="家"),status=400)["code"],"invalid_input")
    check("duplicate username",api(register,None,signup("Owner",inviteCode=code),status=409)["code"],"username_taken")
    guest = create("guest", inviteCode=code.lower(), role="admin")
    check("invited role and home", [guest["role"],guest["familyId"]], ["member",owner["familyId"]])
    check("redeemed hidden",api(invitations,"owner"),[])
    check("reuse rejected",api(register,None,signup("again",inviteCode=code),status=400)["code"],"invalid_invite")
    ticket = issue()
    for method, path in [("GET",invitations), ("POST",invitations), ("DELETE",invitations+"/"+ticket["id"])]:
        check("member denied " + method,api(path,"guest",method=method,status=403)["code"],"admin_only")
    join = {"inviteCode":ticket["code"]}
    budget = {"limitCents":50000,"thresholdPercent":80}
    check("invited cannot edit family budget",api("budgets/family/2026-12","guest",budget,"PUT",403)["code"],"admin_only")
    create("has_budget")
    api("budgets/family/2026-12","has_budget",budget,"PUT")
    for who in ("admin", "guest", "has_budget"):
        check("cannot move "+who,api("family/join",who,join,status=409)["code"],"family_in_use")

    solo = create("solo")
    check("default home name",solo["familyName"],"小明的家")
    own_code = issue("solo")["code"]
    check("self join",api("family/join","solo",{"inviteCode":own_code},status=400)["code"],"invalid_input")
    check("self join rolled back",len(api(invitations,"solo")),1)
    personal = api("accounts","solo")
    data = (SAMPLES / "demo.csv").read_bytes()
    batch = preview(data, "solo", account_id=personal[0]["id"])
    confirm(batch,[2],"solo")
    api("budgets/personal/2026-12","solo",budget,"PUT")
    path = "transactions?month=2026-12"
    before = api(path,"solo")["rows"]
    visibility = "transactions/"+before[0]["id"]+"/visibility"
    api(visibility,"solo",{"visibility":"family"},"PATCH")
    check("shared history blocks move",api("family/join","solo",join,status=409)["code"],"family_in_use")
    api(visibility,"solo",{"visibility":"private"},"PATCH")
    joined = api("family/join","solo",join)
    check("move role and home",[joined["role"],joined["familyId"]],["member",owner["familyId"]])
    check("existing session updated",api("auth/me","solo"),joined)
    check("previous code removed",api(register,None,signup("again",inviteCode=own_code),status=400)["code"],"invalid_invite")
    check("retain account",api("accounts","solo"),personal)
    check("retain personal budget",api("budgets?month=2026-12","solo")["limitCents"],50000)
    check("retain personal transactions",api(path,"solo")["rows"],before)
    check("private after join",api(path+"&scope=family","owner")["rows"],[])
    api(visibility,"solo",{"visibility":"family"},"PATCH")
    check("explicit sharing",len(api(path+"&scope=family","guest")["rows"]),1)
    check("owner personal still empty",api(path,"owner")["rows"],[])
    race = issue()["code"]
    with ThreadPoolExecutor(max_workers=2) as pool:
        statuses = list(pool.map(lambda who: api(register,None,signup(who,inviteCode=race),status=None), ("racer1","racer2")))
    check("single redemption under concurrency",sorted(statuses),[200,400])
    check("only one additional member",len(api("family","owner")["members"]),4)
    with closing(sqlite3.connect(db)) as conn:
        check("no failed users",conn.execute("SELECT count(*) FROM Users WHERE Username IN ('again','racer1','racer2')").fetchone()[0],1)
        check("old home deleted",conn.execute("SELECT count(*) FROM Families WHERE lower(Id)=?",(solo["familyId"],)).fetchone()[0],0)
        check("membership foreign keys",conn.execute("PRAGMA foreign_key_check").fetchall(),[])


def run(db):
    global account
    with urlopen(base + "/openapi/v1.json", timeout=15) as response:
        spec = json.load(response)
    spec["servers"] = [{"url": "http://127.0.0.1:5080/"}]
    check("OpenAPI paths", len(spec["paths"]), 18)
    check("OpenAPI operations", sum(len(v) for v in spec["paths"].values()), 19)
    check("OpenAPI matches committed export", spec, json.loads((ROOT / "docs/openapi.json").read_text()))
    report["checks"][-1].update(expected=True, actual=True)
    check("missing token", api("auth/me", None, status=401)["code"], "unauthorized")
    check("bad password", api("auth/login", None, {"username":"admin","password":"bad"}, status=401)["code"], "login_failed")
    for user in ("admin", "member"):
        tokens[user] = api("auth/login", None, {"username":user,"password":"Demo123!"})["token"]
        check(user + " role", api("auth/me", user)["role"], user)
        check(user + " family", len(api("family", user)["members"]), 2)
    account = api("accounts")[0]["id"]
    cats = {x["name"]: x["id"] for x in api("categories")}
    names = {v:k for k,v in cats.items()}
    tx = "transactions?month=2026-12"
    family = "&scope=family"
    total = "reports/summary?month=2026-12"
    budget = "budgets?month=2026-12"
    check("invalid month", api("budgets?month=2026-13", status=400)["code"], "invalid_input")
    check("invalid scope", api(total + "&scope=all", status=400)["code"], "invalid_input")
    check("admin personal expense", api(total)["expenseCents"], 13800)
    check("member personal expense", api(total, "member")["expenseCents"], 7300)
    check("shared expense", api(total+family, "member")["expenseCents"], 18800)
    check("exclude private salary", api(total+family, "member")["incomeCents"], 0)
    check("shared list", sorted(r["description"] for r in api(tx+family, "member")["rows"]), ["家庭聚餐", "家庭超市"])
    check("personal list", len(api(tx, "member")["rows"]), 2)
    check("category filter", len(api(tx+"&categoryId="+cats["餐饮"])["rows"]), 2)
    check("unset personal limit", api(budget)["limitCents"], None)
    check("family warning", api(budget+family,"member")["warning"], True)
    if not args.live:
        for question, expected in [
            ("我花了多少钱？", 7300), ("家里开销怎么样？", 18800),
            ("我在交通上花了多少", 500), ("家庭共享的吃饭支出", 12000),
            ("我还剩多少钱", -7300), ("2026年11月我花了多少钱", 0),
            ("我今年花了多少钱", "clarify"), ("最近一周支出", "clarify"),
            ("11月和12月支出", "clarify"), ("其他成员的收入", "unsupported"),
            ("预算还剩多少", "unsupported")
        ]:
            reply = api("ai/chat", "member", {"question": question, "month": "2026-12"})
            check(question, reply["result"]["amountCents"] if reply["result"] else reply["status"], expected)
    for user, question, *expected in json.loads((SAMPLES / "questions.json").read_text()):
        t0 = time.perf_counter()
        reply = api("ai/chat", user, {"question":question})
        ms = round((time.perf_counter() - t0) * 1000, 2)
        result = reply["result"]
        actual = [result[k] for k in ("scope","metric","category","amountCents")] if result else [reply["status"]]
        report["questions"].append(dict(user=user, question=question, expected=expected, actual=actual, ms=ms, reply=reply))
        if not args.live:
            check(question, actual, expected)
            if result:
                check(question+" fallback", reply["status"], "degraded")
                check(question+" month", result["month"], "2026-11" if "11月" in question else "2026-12")
    setting = {"limitCents": 30000, "thresholdPercent": 80, "role":"admin"}
    check("member budget write", api("budgets/family/2026-12","member",setting,"PUT",403)["code"], "admin_only")
    check("rejected write unchanged", api(budget+family)["limitCents"], 20000)
    check("admin budget write", api("budgets/family/2026-12","admin",setting,"PUT")["remainingCents"],11200)
    check("personal threshold inclusive", api("budgets/personal/2026-12",body={"limitCents":17250,"thresholdPercent":80},method="PUT")["warning"], True)
    own = next(x for x in api(tx)["rows"] if x["description"]=="食堂午饭")
    check("legacy source", own["categorySource"], "unknown")
    path = "transactions/" + own["id"]
    for op, payload in [("visibility", {"visibility":"family"}), ("category", {"categoryId":None})]:
        check("blocked non-owner "+op,api(path+"/"+op,"member",payload,"PATCH",404)["code"],"not_found")
    for visibility, expected in (("family",20600),("private",18800)):
        api(path+"/visibility",body={"visibility":visibility},method="PATCH")
        check("scope after "+visibility,api(total+family,"member")["expenseCents"],expected)
    check("wrong category direction",api(path+"/category",body={"categoryId":cats["工资"]},method="PATCH",status=400)["code"],"invalid_input")
    cleared = api(path+"/category",body={"categoryId":None},method="PATCH")
    check("clear category",cleared["categoryId"],None)
    check("cleared source", cleared["categorySource"], "uncategorized")
    corrected = api(path+"/category",body={"categoryId":cats["餐饮"]},method="PATCH")
    check("correct category",corrected["categoryId"],cats["餐饮"])
    check("manual source", corrected["categorySource"], "manual")
    data = (SAMPLES / "demo.csv").read_bytes()
    check("non-owner preview",preview(data,"member",404)["code"],"not_found")
    check("invalid encoding",preview(b"\xff",status=400)["code"],"invalid_input")
    wx = ("说明\n\n交易时间,交易类型,交易对方,商品,收/支,金额(元),支付方式,当前状态,交易单号,商户单号,备注\n"
          '2026-12-01 10:30:00,消费,样例店,"面包,牛奶",支出,¥8.50,零钱,支付成功,1,,/\n')
    row = preview(wx.encode("utf-8-sig"))["rows"][0]
    check("wechat preview", [row["rowId"], row["description"], row["amountCents"], row["direction"]],
          [4, "面包,牛奶", 850, "expense"])
    ali = ("账单说明\n交易时间,交易分类,交易对方,对方账号,商品说明,收/支,金额,收/付款方式,交易状态,交易订单号,商家订单号,备注,\n"
           "2026-12-02 09:30:00,其他,示例商户,,/,收入,20.00,余额,交易成功,2,,,\n"
           "2026-12-03 09:30:00,其他,示例商户,,转账,不计收支,20.00,余额,交易成功,3,,,\n")
    result = preview(ali.encode("gb18030"))
    check("alipay preview", [(r["description"], r["direction"], r["amountCents"]) for r in result["rows"]],
          [("示例商户", "income", 2000)])
    check("alipay excluded", [r["rowId"] for r in result["errors"]], [4])
    batch = preview(data)
    check("preview valid",len(batch["rows"]),7)
    check("invalid rows",[r["rowId"] for r in batch["errors"]],[9,10,11])
    check("duplicates",[r["rowId"] for r in batch["rows"] if r["duplicate"]],[8])
    check("preserve preview order",[r["rowId"] for r in batch["rows"]],list(range(2,9)))
    def signature(row):
        return [row[k] for k in ("date","description","amountCents","direction")]
    check("file duplicate 7 matches 2",signature(batch["rows"][5]),signature(batch["rows"][0]))
    check("ledger duplicate 8",signature(batch["rows"][6]),signature(own))
    check("cents",batch["rows"][0]["amountCents"],2501)
    check("preview no inserts",len(api(tx)["rows"]),3)
    check("non-owner confirmation",confirm(batch,[2],"member",404)["code"],"not_found")
    check("invalid selection",confirm(batch,[9],status=400)["code"],"invalid_input")
    check("double selection",confirm(batch,[2,2],status=400)["code"],"invalid_input")
    result = confirm(batch,[2,3,4,5,6])
    report["import"] = result
    check("imported",result["importedCount"],5)
    check("skipped",result["skippedCount"],2)
    check("rules only count selected",result["ruleClassifiedCount"],4)
    check("classification partition",sum(result[k] for k in
          ("ruleClassifiedCount","aiClassifiedCount","uncategorizedCount")), result["importedCount"])
    imported = [r for r in api(tx)["rows"] if r["date"] >= "2026-12-10"]
    check("rules on list",sum(r["categorySource"] == "rules" for r in imported),4)
    check("model on list",sum(r["categorySource"] == "deepseek" for r in imported),result["aiClassifiedCount"])
    check("uncategorized on list",sum(r["categorySource"] == "uncategorized" and r["categoryId"] is None
                                        for r in imported),result["uncategorizedCount"])
    if not args.live:
        check("uncategorized",result["uncategorizedCount"],1)
        check("model disabled",result["aiClassifiedCount"],0)
        check("OpenAPI confirm example",result,spec["components"]["schemas"]["ConfirmDto"]["examples"][0])
    target = next(r for r in imported if r["description"] == "星河小铺")
    edit = "transactions/" + target["id"] + "/category"
    check("manual replacement",api(edit,body={"categoryId":cats["购物"]},method="PATCH")["categorySource"],"manual")
    check("manual persisted",next(r for r in api(tx)["rows"] if r["id"]==target["id"])["categorySource"],"manual")
    check("clear replacement",api(edit,body={"categoryId":None},method="PATCH")["categorySource"],"uncategorized")
    check("clear persisted",next(r for r in api(tx)["rows"] if r["id"]==target["id"])["categorySource"],"uncategorized")
    with closing(sqlite3.connect(db)) as conn:
        raw = conn.execute("SELECT ResultJson FROM Imports WHERE lower(Id)=?", (batch["importId"],)).fetchone()[0]
        check("unchanged batch snapshot",json.loads(raw),result)
    check("batch replay",confirm(batch,[2],status=409)["code"],"already_confirmed")
    check("personal budget after import",api(budget)["usedCents"],40791)
    check("family unchanged by import",api(total+family,"member")["expenseCents"],18800)
    second = preview(data)
    check("all duplicates",sum(x["duplicate"] for x in second["rows"]),7)
    check("both match ledger", [r["rowId"] for r in second["rows"]
          if r["duplicate"] and signature(r)==signature(batch["rows"][0])], [2,7])
    with ThreadPoolExecutor(2) as pool:
        codes = list(pool.map(lambda _: confirm(second,[2],status=None),range(2)))
    check("parallel confirmation",sorted(codes),[200,409])
    check("keep duplicate once",len(api(tx)["rows"]),9)
    check("quoted CSV and BOM",preview('\ufeffdate,description,amount,direction\n2026-12-31,"a,b",1.02,expense'.encode())["rows"][0]["description"],"a,b")
    check("invalid CSV header",preview(b"bad",status=400)["code"],"invalid_input")
    with (SAMPLES / "classification.csv").open() as f:
        rows = list(csv.reader(f))
    buf = io.StringIO()
    csv.writer(buf).writerows(row[:4] for row in rows)
    batch = preview(buf.getvalue().encode())
    started = time.perf_counter()
    result = confirm(batch,[r["rowId"] for r in batch["rows"]])
    batch_ms = round((time.perf_counter() - started) * 1000, 2)
    predicted = {x["description"]:names.get(x["categoryId"]) for x in api(tx)["rows"]}
    labels = [{"text":r[1],"expected":r[-1],"actual":predicted[r[1]]} for r in rows[1:]]
    report["classification"] = dict(rows=labels,status=result["aiStatus"],confirmMs=batch_ms,
        correct=sum(r["expected"]==r["actual"] for r in labels), classified=sum(r["actual"] is not None for r in labels))
    if not args.live:
        check("rules matched",report["classification"]["correct"],8)
        check("rules covered",report["classification"]["classified"],8)
    with closing(sqlite3.connect(db)) as conn:
        check("foreign keys",conn.execute("pragma foreign_key_check").fetchall(),[])
        check("SQLite integrity",conn.execute("pragma integrity_check").fetchone()[0],"ok")
        check("ledger row count",conn.execute("select count(*) from Transactions").fetchone()[0],23)
    if not args.live:
        check("no order key in preview", "orderKey" in row, False)
        wx2 = wx.replace(",1,,/", ",2,,/")
        pair = wx + wx2.splitlines()[-1] + "\n"
        first = preview(pair.encode())
        check("distinct orders in file", [r["duplicate"] for r in first["rows"]], [False,False])
        confirm(first,[5])
        check("only confirmed order matches", [r["duplicate"] for r in preview(pair.encode())["rows"]], [False,True])
        check("same order edited description",preview(wx2.replace("面包","蛋糕").encode())["rows"][0]["duplicate"],True)
        check("different platform",preview(ali.encode("gb18030"))["rows"][0]["duplicate"],False)
        check("missing id",preview(wx2.replace(",2,,/", ",,,/").encode())["rows"][0]["duplicate"],False)
    check_membership(db)


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as tmp:
        db = Path(tmp) / "test.db"
        env = dict(os.environ, LEDGER_DB=str(db), ASPNETCORE_URLS="http://127.0.0.1:0",
                   Logging__LogLevel__Default="Warning", Logging__LogLevel__Microsoft__Hosting__Lifetime="Information")
        if args.live and not env.get("DEEPSEEK_API_KEY"):
            raise SystemExit("Set DEEPSEEK_API_KEY for --live")
        if args.live:
            report["requestedModel"] = env.get("DEEPSEEK_MODEL", "deepseek-flash")
            env["Logging__LogLevel__DeepSeek"] = "Information"
        if not args.live:
            env.pop("DEEPSEEK_API_KEY", None)
        env["Logging__LogLevel__Microsoft.Hosting.Lifetime"] = "Information"
        dotnet = str(ROOT / "scripts/dotnet.sh") if os.name != "nt" else "dotnet"
        proc = subprocess.Popen([dotnet, "bin/Debug/net10.0/SmartLedger.Api.dll"], cwd=ROOT/"backend",
                                env=env,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True)
        try:
            for line in proc.stdout:
                if "Now listening on:" in line:
                    base = line.split()[-1]
                    break
                print(line.strip())
            else:
                raise RuntimeError("server failed to start")
            run(db)
        finally:
            proc.terminate()
            proc.wait(timeout=10)
            if args.live:
                lines = [line.strip() for line in proc.stdout]
                report["modelCalls"] = [json.loads(line.removeprefix("ModelCall "))
                                        for line in lines if line.startswith("ModelCall ")]
                failures = [line for line in lines if "启用本地降级" in line]
                report["modelErrors"] = failures
                for warning in sorted(set(failures)):
                    print(failures.count(warning), warning)
    print(len(report["checks"]), "checks passed", report["mode"])
    if args.save:
        args.save.write_text(json.dumps(report, ensure_ascii=False, indent=2)+"\n")
    if args.live:
        queries = [q for q in report["questions"] if len(q["expected"]) == 4]
        accepted = sum(q["reply"]["source"] == "deepseek" and q["reply"]["status"] == "ok" for q in queries)
        classification = report["classification"]["status"]
        print(f"DeepSeek intents accepted: {accepted}/{len(queries)}. Classification: {classification}.")
        if not accepted and classification not in ("deepseek", "partial"):
            raise SystemExit("No verified model results. Check credentials, account balance and network.")
