"""Local-only DeepSeek setup and opt-in launching for SmartLedger."""
import argparse
import getpass
import os
from pathlib import Path
import stat
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
CONFIG = ROOT / ".env.local"
NAME = "DEEPSEEK_API_KEY"


def validate(value):
    if not value or not value.isascii() or not value.isprintable() or any(c.isspace() for c in value):
        raise SystemExit("密钥为空或含空白、非法字符，请重新配置。")
    return value


def setup():
    if not sys.stdin.isatty():
        raise SystemExit("请在本机交互式终端中运行 setup。")
    if CONFIG.is_symlink() or (CONFIG.exists() and
            (len(CONFIG.read_bytes().splitlines()) != 1 or
             not CONFIG.read_bytes().startswith((NAME + "=").encode()))):
        raise SystemExit("现有 .env.local 包含其他配置，未覆盖。")
    value = validate(getpass.getpass("粘贴 DeepSeek API Key 后回车（输入不显示）：").strip())
    with tempfile.TemporaryDirectory(dir=ROOT, prefix=".env.tmp-") as folder:
        tmp = Path(folder) / "key"
        with tmp.open("x", encoding="ascii") as f:
            os.chmod(tmp, 0o600)
            f.write(f"{NAME}={value}\n")
        os.replace(tmp, CONFIG)
    print("已保存到项目根目录 .env.local，仅在显式启动时读取。")


def load_key():
    if CONFIG.is_symlink():
        raise SystemExit("不读取符号链接。")
    if not CONFIG.exists():
        if os.environ.get(NAME):
            return validate(os.environ[NAME])
        raise SystemExit("尚未配置。请先运行 python3 scripts/deepseek.py setup")
    if os.name == "posix" and stat.S_IMODE(CONFIG.stat().st_mode) & 0o077:
        raise SystemExit("请先执行 chmod 600 .env.local")
    for line in CONFIG.read_text(encoding="utf-8").splitlines():
        if line.startswith(NAME + "="):
            return validate(line.split("=", 1)[1].strip())
    raise SystemExit("未找到 DEEPSEEK_API_KEY。")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=["setup", "check", "test", "run"])
    action = parser.parse_args().action
    if action == "setup":
        setup()
    else:
        os.environ[NAME] = load_key()
        os.chdir(ROOT)
        if action == "check":
            print("本地配置已读取，尚未联网验证。")
        elif action == "test":
            os.execv(sys.executable, [sys.executable, "tests/check.py", "--live", "--save", "live-results.json"])
        else:
            dotnet = "dotnet" if os.name == "nt" else "./scripts/dotnet.sh"
            os.execvp(dotnet, [dotnet, "run", "--project", "backend", "--no-build"])
