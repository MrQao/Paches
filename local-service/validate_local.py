"""Verify cached model inference over the real localhost HTTP route (no cloud calls).
Usage: python validate_local.py path/to/pcm16.wav [--expected hello]
"""
import argparse
import json
import os
import threading
import urllib.request
from pathlib import Path

from server import CompanionService, make_server


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("wav", type=Path)
    parser.add_argument("--model", default="small")
    parser.add_argument("--language", default="en")
    parser.add_argument("--expected", default="")
    args = parser.parse_args()
    os.environ["HF_HUB_OFFLINE"] = "1"
    service = CompanionService(model=args.model, offline=True)
    service.load_model()
    server = make_server("127.0.0.1", 0, service, "validation-only")
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    base = "http://127.0.0.1:" + str(server.server_port)
    headers = {"Authorization": "Bearer validation-only"}
    try:
        with opener.open(urllib.request.Request(base + "/health", headers=headers)) as response:
            health = json.load(response)
            assert health["asr_loaded"], health
        request = urllib.request.Request(base + "/transcribe?language=" + args.language,
                                         args.wav.read_bytes(), {**headers, "Content-Type": "audio/wav"})
        with opener.open(request, timeout=90) as response:
            transcript = json.load(response)
        assert isinstance(transcript.get("text"), str), transcript
        if args.expected:
            assert args.expected.lower() in transcript["text"].lower(), transcript
        print(json.dumps({"offline_model_loaded": True, "http_transcription": transcript}, ensure_ascii=False))
    finally:
        server.shutdown()
        server.server_close()
        thread.join()


if __name__ == "__main__":
    main()
