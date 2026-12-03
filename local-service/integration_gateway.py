"""Test-only gateway: real cached Whisper, deterministic fake chat and WAV fixture.
Never calls provider APIs and never reads provider keys. Use only with Unity pipeline validation.
"""
import argparse
import json
import threading
import time
from pathlib import Path

from server import CompanionService, ServiceError, make_server


class IntegrationService(CompanionService):
    def __init__(self, audio):
        super().__init__()
        self.audio = audio
        self.seen = set()
        self.lock = threading.Lock()

    def chat(self, data):
        text = data["messages"][-1]["content"]
        with self.lock:
            first = text not in self.seen
            self.seen.add(text)
        if "TEST_RETRY" in text and first:
            raise ServiceError(429, "Injected temporary rate limit.", retryable=True)
        if "TEST_SLOW" in text:
            time.sleep(2)
        content = "not valid JSON" if "TEST_INVALID" in text else json.dumps({
            "reply": "Reply: " + text[:100], "memory_summary": "测试用户说：" + text[:100], "emotion": "happy", "voice_style": "gentle", "gesture": "", "destination": "", "duration": 0.5, "orchestration": "langchain.respond.v1"})
        return json.dumps({"choices": [{"message": {"content": content}, "finish_reason": "stop"}]}).encode()

    def tts(self, data):
        return self.audio


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", type=int, default=18765)
    parser.add_argument("--audio", type=Path, default=Path(__file__).parent / "models/validation-speech.wav")
    args = parser.parse_args()
    service = IntegrationService(args.audio.read_bytes())
    service.load_model()
    server = make_server("127.0.0.1", args.port, service, "pipeline-validation")
    print("PIPELINE_GATEWAY_READY", flush=True)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()


if __name__ == "__main__":
    main()
