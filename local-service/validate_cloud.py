"""One real DeepSeek request using .env, printing no credentials."""
import json
import os
from pathlib import Path
from server import CompanionService, ServiceError

for line in (Path(__file__).parent / ".env").read_text(encoding="utf-8-sig").splitlines():
    if "=" not in line or line.lstrip().startswith("#"): continue
    key, value = line.split("=", 1)
    if key.strip() in ("DEEPSEEK_API_KEY", "DEEPSEEK_MODEL"):
        os.environ[key.strip()] = value.strip().strip('"').strip("'")
try:
    data = CompanionService().chat({"messages": [
        {"role": "system", "content": 'You are Paches, a friendly cat spirit. Reply in Chinese with ONLY JSON: {"reply":"short friendly line","action":"NavSit","emotion":"happy"}.'},
        {"role": "user", "content": "Hello, can we sit together?"}
    ]})
    response = json.loads(json.loads(data)["choices"][0]["message"]["content"])
    assert isinstance(response.get("reply"), str) and response["reply"].strip()
    assert response.get("action") == "NavSit"
    print("DEEPSEEK_LIVE_VALIDATION_PASSED")
    print("Reply characters:", len(response["reply"]))
except ServiceError as exc:
    print("DeepSeek validation failed:", exc.status, exc.message)
    raise SystemExit(1)
except Exception as exc:
    print("DeepSeek validation failed:", type(exc).__name__)
    raise SystemExit(1)
