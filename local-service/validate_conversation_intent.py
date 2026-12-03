"""Live semantic intent regression against the configured DeepSeek model.

Uses synthetic utterances only; never prints credentials or saves dialogue memory.
"""
import os
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

from companion_chain import run_turn


def main():
    env_path = Path(__file__).parent / ".env"
    if env_path.exists():
        for line in env_path.read_text(encoding="utf-8-sig").splitlines():
            if "=" not in line or line.lstrip().startswith("#"):
                continue
            name, value = line.split("=", 1)
            if name.strip() in ("DEEPSEEK_API_KEY", "DEEPSEEK_MODEL"):
                os.environ[name.strip()] = value.strip().strip('"').strip("'")
    key = os.environ.get("DEEPSEEK_API_KEY")
    if not key:
        raise SystemExit("DeepSeek key is not configured; live intent checks not run.")
    cases = [
        ("走开", "end"), ("滚开", "end"),
        ("你能不能让我一个人待着，我现在不想聊了", "end"),
        ("走开，不要再跟着我了", "end"),
        ("不要走开，继续陪着我", ("continue", "recall")),
        ("如果我说滚开，你会怎么理解这句话？", "continue"),
        ("回来吧，继续跟着我", "recall"),
    ]

    def check(case):
        text, expected = case
        plan = run_turn({"scene": {"points": [], "gestures": []}},
                        [{"role": "user", "content": text}], key, on_reply=lambda _: None)
        actual = plan.get("conversation_intent")
        if actual not in (expected if isinstance(expected, tuple) else (expected,)):
            raise AssertionError(f"{text}: expected {expected}, got {actual}")
        if actual == "end" and (plan["destination"] or plan["gesture"]):
            raise AssertionError("End intent must not execute a navigation/gesture plan")
        return f"PASS {text}: {actual}"

    with ThreadPoolExecutor(max_workers=3) as pool:
        for result in pool.map(check, cases):
            print(result, flush=True)
    print(f"{len(cases)} live semantic intent checks passed.")


if __name__ == "__main__":
    main()
