"""Run an isolated Unity pipeline validation with local services; never print keys."""
import argparse
import os
from pathlib import Path
import subprocess
import sys
import time
import urllib.error
import urllib.request


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--live", action="store_true", help="Use configured DeepSeek and local Piper; otherwise inject deterministic chat/audio.")
    parser.add_argument("--unity", default="C:/Program Files/Unity/Hub/Editor/2022.3.11f1/Editor/Unity.exe")
    args = parser.parse_args()
    service_root = Path(__file__).resolve().parent
    repo = service_root.parent
    env = os.environ.copy()
    if args.live:
        for line in (service_root / ".env").read_text(encoding="utf-8-sig").splitlines():
            if "=" not in line or line.lstrip().startswith("#"): continue
            name, value = line.split("=", 1)
            if name.strip() in ("DEEPSEEK_API_KEY", "DEEPSEEK_MODEL", "PIPER_MODEL"):
                env[name.strip()] = value.strip().strip('"').strip("'")
    token = "pipeline-live-validation" if args.live else "pipeline-validation"
    port = 18766 if args.live else 18765
    env["PACHES_SERVICE_TOKEN"] = token
    gateway_args = [sys.executable, str(service_root / ("server.py" if args.live else "integration_gateway.py")), "--port", str(port)]
    if args.live: gateway_args.append("--warmup")
    log = repo / ("unity-validation-live.log" if args.live else "unity-validation-pipeline.log")
    method = "CompanionLiveValidation.Run" if args.live else "CompanionPipelineValidation.Run"
    marker = "COMPANION_LIVE_VALIDATION_PASSED" if args.live else "COMPANION_PIPELINE_VALIDATION_PASSED"
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    with (service_root / "models/validation-service.log").open("w", encoding="utf-8") as service_log:
        gateway = subprocess.Popen(gateway_args, cwd=repo, env=env, stdout=service_log, stderr=service_log,
                                   creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        try:
            request = urllib.request.Request(f"http://127.0.0.1:{port}/health", headers={"Authorization": "Bearer " + token})
            for _ in range(60):
                if gateway.poll() is not None: raise RuntimeError("Validation service failed; see local models/validation-service.log")
                try:
                    with opener.open(request, timeout=2): break
                except (OSError, urllib.error.URLError): time.sleep(0.5)
            else: raise RuntimeError("Validation service startup timed out")
            unity_env = os.environ.copy()  # Provider key stays with the service process only.
            unity_env.pop("DEEPSEEK_API_KEY", None)
            unity = subprocess.Popen([args.unity, "-batchmode", "-nographics", "-projectPath", str(repo / "VirtualBuddy"),
                                      "-executeMethod", method, "-logFile", str(log)], env=unity_env,
                                     creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
            try:
                code = unity.wait(timeout=180)
            except subprocess.TimeoutExpired:
                unity.terminate(); unity.wait(timeout=15); raise RuntimeError("Unity validation timed out")
            text = log.read_text(encoding="utf-8", errors="replace")
            if code != 0 or marker not in text: raise RuntimeError("Unity validation failed; inspect " + log.name)
            print(marker)
        finally:
            gateway.terminate()
            try: gateway.wait(timeout=10)
            except subprocess.TimeoutExpired: gateway.kill(); gateway.wait()


if __name__ == "__main__":
    try: main()
    except Exception as exc:
        print(type(exc).__name__ + ": " + str(exc))
        raise SystemExit(1)
