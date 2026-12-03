"""Local Whisper recognition, Piper synthesis and credential-holding DeepSeek gateway.

The HTTP server is for localhost or a trusted LAN. Put TLS in front of it for
untrusted networks. Provider requests always use normal HTTPS verification.
"""
from __future__ import annotations

import argparse
from array import array
import hmac
import io
import json
import logging
import os
import re
import ssl
import sys
import unicodedata
from pathlib import Path
import threading
import urllib.error
import urllib.parse
import urllib.request
import wave
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

LOG = logging.getLogger("paches")
MAX_BODY = 4 * 1024 * 1024
os.environ.setdefault("HF_HOME", str(Path(__file__).resolve().parent / "models"))


def clean_transcription(segments) -> str:
    """Reject uncertain segments and standalone outro boilerplate, not keywords in speech."""
    parts = []
    for segment in segments:
        if (getattr(segment, "no_speech_prob", 0.0) > 0.6
                or getattr(segment, "avg_logprob", 0.0) < -1.0
                or getattr(segment, "compression_ratio", 0.0) > 2.4):
            continue
        parts.append(segment.text)
    text = "".join(parts).strip()
    # Filter complete sentences independently, so an outro cannot contaminate
    # an otherwise valid utterance. Keep mentions/negations within a sentence.
    sentences = re.findall(r"[^。！？!?\n]+[。！？!?\n]*|[。！？!?\n]+", text)
    return "".join(sentence for sentence in sentences if not is_canned_outro(sentence)).strip()


def is_canned_outro(text: str) -> bool:
    normalized = "".join(c for c in unicodedata.normalize("NFKC", text)
                         if not c.isspace() and not unicodedata.category(c).startswith("P"))
    # Match only an entire canned outro. Mentions, negations and quoted requests survive.
    outro = (r"(?:请|请大家|欢迎|欢迎大家|记得|别忘了|不要忘了|感谢|谢谢)?"
             r"(?:关注|点赞|订阅|订閱|点贊|點贊|转发|轉發|收藏|分享|投币|投幣)"
             r"(?:(?:并|并且|和|及|与|加|再|支持|我的频道|本频道|频道|頻道|我们|我們|我|哦|喔|吧|谢谢|謝謝)*"
             r"(?:关注|關注|点赞|订阅|訂閱|点贊|點贊|转发|轉發|收藏|分享|投币|投幣))*"
             r"(?:我的频道|本频道|频道|頻道|我们|我們|我|支持|哦|喔|吧|谢谢|謝謝)*")
    actions = re.findall(r"关注|關注|点赞|订阅|訂閱|点贊|點贊|转发|轉發|收藏|分享|投币|投幣", normalized)
    return len(set(actions)) >= 2 and re.fullmatch(outro, normalized) is not None


def is_near_silent_wav(body: bytes) -> bool:
    """Only reject digital silence/very low level input; VAD handles other noise."""
    with wave.open(io.BytesIO(body), "rb") as audio:
        samples = array("h", audio.readframes(audio.getnframes()))
    if sys.byteorder != "little":
        samples.byteswap()
    return max((abs(sample) for sample in samples), default=0) <= 32


class ServiceError(Exception):
    def __init__(self, status: int, message: str, retryable: bool = False):
        self.status, self.message, self.retryable = status, message, retryable


def validate_wav(body: bytes) -> None:
    try:
        with wave.open(io.BytesIO(body), "rb") as audio:
            channels, rate, frames = audio.getnchannels(), audio.getframerate(), audio.getnframes()
            if (audio.getsampwidth() != 2 or channels not in (1, 2)
                    or not 8000 <= rate <= 48000 or not 0 < frames <= rate * 60
                    or audio.getcomptype() != "NONE"):
                raise ServiceError(400, "Expected PCM16 WAV, mono/stereo, 8-48kHz, at most 60 seconds.")
            if len(audio.readframes(frames)) != frames * channels * 2:
                raise ServiceError(400, "Truncated WAV data.")
    except (wave.Error, EOFError) as exc:
        raise ServiceError(400, "Invalid WAV file.") from exc


def validate_messages(data: dict) -> list[dict]:
    messages = data.get("messages")
    if not isinstance(messages, list) or not 1 <= len(messages) <= 41:
        raise ServiceError(400, "Expected 1-41 messages.")
    clean = []
    for item in messages:
        if (not isinstance(item, dict) or item.get("role") not in ("system", "user", "assistant")
                or not isinstance(item.get("content"), str) or not item["content"].strip()):
            raise ServiceError(400, "Invalid message role/content.")
        clean.append({"role": item["role"], "content": item["content"]})
    if sum(len(m["content"]) for m in clean) > 64000:
        raise ServiceError(413, "Conversation is too long.")
    return clean


class NoProviderRedirects(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        raise ServiceError(502, "Provider redirect refused.")


def upstream(url: str, payload: dict, headers: dict, timeout: int = 65) -> bytes:
    request = urllib.request.Request(url, json.dumps(payload, ensure_ascii=False).encode("utf-8"),
                                     {"Content-Type": "application/json", **headers}, method="POST")
    try:
        # Require standard certificate and hostname verification; never forward keys on redirects.
        opener = urllib.request.build_opener(NoProviderRedirects(), urllib.request.HTTPSHandler(context=ssl.create_default_context()))
        with opener.open(request, timeout=timeout) as response:
            result = response.read(16 * 1024 * 1024 + 1)
            if len(result) > 16 * 1024 * 1024:
                raise ServiceError(502, "Provider response exceeded the limit.")
            return result
    except urllib.error.HTTPError as exc:
        LOG.warning("Provider HTTP status %s", exc.code)
        if exc.code == 429:
            raise ServiceError(429, "Provider rate limit; please wait.", retryable=True) from exc
        transient = exc.code in (500, 502, 503, 504)
        raise ServiceError(502, "Provider rejected the request. Check server credentials, quota and model.", retryable=transient) from exc
    except (urllib.error.URLError, TimeoutError, OSError) as exc:
        certificate_error = isinstance(exc, ssl.SSLError) or isinstance(getattr(exc, "reason", None), ssl.SSLError)
        raise ServiceError(502, "Provider certificate verification failed." if certificate_error else
                           "Provider connection failed or timed out.", retryable=not certificate_error) from exc


class CompanionService:
    def __init__(self, model="small", device="cpu", compute_type="int8", offline=True, tts_model=None):
        self.model_path, self.device, self.compute_type, self.offline = model, device, compute_type, offline
        self.model = None
        self.asr_lock = threading.Lock()
        self.chat_lock = threading.BoundedSemaphore(2)
        self.tts_model_path = Path(tts_model or os.environ.get("PIPER_MODEL") or str(Path(__file__).parent / "models/piper/zh_CN-huayan-medium.onnx"))
        self.voice = None
        self.tts_lock = threading.Lock()

    def load_voice(self):
        if self.voice is None:
            if not self.tts_model_path.is_file() or not Path(str(self.tts_model_path) + ".json").is_file():
                raise ServiceError(503, "Download the local Piper voice model first.")
            from piper import PiperVoice
            self.voice = PiperVoice.load(str(self.tts_model_path))
        return self.voice

    def load_model(self):
        if self.model is None:
            if self.offline:
                os.environ["HF_HUB_OFFLINE"] = "1"
            from faster_whisper import WhisperModel
            self.model = WhisperModel(self.model_path, device=self.device,
                                      compute_type=self.compute_type, local_files_only=self.offline)
        return self.model

    def transcribe(self, body: bytes, language: str, wake: bool = False) -> dict:
        validate_wav(body)
        if language != "auto" and (not language.isalpha() or not 2 <= len(language) <= 3):
            raise ServiceError(400, "Language must be auto or a language code such as zh/en.")
        if not self.asr_lock.acquire(blocking=False):
            raise ServiceError(429, "Recognizer is busy; try again shortly.", retryable=True)
        try:
            if is_near_silent_wav(body):
                return {"text": "", "language": language}
            model = self.load_model()
            segments, info = model.transcribe(io.BytesIO(body), language=None if language == "auto" else language,
                                              task="transcribe", initial_prompt="Paches. Patches." if wake else
                                              "以下是简体中文日常对话，请保留原语言，不要翻译。" if language == "zh" else None,
                                              beam_size=5, vad_filter=True, condition_on_previous_text=False,
                                              temperature=0.0)
            return {"text": clean_transcription(segments), "language": info.language}
        finally:
            self.asr_lock.release()

    def chat(self, data: dict, on_reply=None) -> bytes:
        messages = validate_messages(data)
        key = os.environ.get("DEEPSEEK_API_KEY", "")
        if not key:
            raise ServiceError(503, "Set DEEPSEEK_API_KEY on the service host.")
        if not self.chat_lock.acquire(blocking=False):
            raise ServiceError(429, "Chat service is busy.", retryable=True)
        try:
            from companion_chain import run_turn
            try:
                plan = run_turn(data, messages, key, on_reply=on_reply) if on_reply else run_turn(data, messages, key)
            except (ValueError, TypeError) as exc:
                raise ServiceError(502, "Invalid voice/emotion/behavior tool response; please retry.") from exc
            except Exception as exc:
                status = getattr(exc, "status_code", None)
                cause, certificate_error = exc, False
                for _ in range(6):
                    if cause is None:
                        break
                    certificate_error |= isinstance(cause, ssl.SSLError) or "CERTIFICATE_VERIFY_FAILED" in str(cause)
                    cause = cause.__cause__
                transient = status in (429, 500, 502, 503, 504) or type(exc).__name__ in ("APITimeoutError", "APIConnectionError")
                raise ServiceError(502, "LangChain/DeepSeek request failed. Check service configuration.",
                                   retryable=transient and not certificate_error) from exc
            return json.dumps({"choices": [{"finish_reason": "stop", "message": {
                "content": json.dumps(plan, ensure_ascii=False)}}]}, ensure_ascii=False).encode("utf-8")
        finally:
            self.chat_lock.release()

    def tts(self, data: dict) -> bytes:
        text = data.get("text")
        if not isinstance(text, str) or not text.strip() or len(text) > 4000:
            raise ServiceError(400, "Expected text with 1-4000 characters.")
        style = data.get("voice_style", "gentle")
        delivery = {"gentle": (1.08, 0.9), "cheerful": (0.92, 1.0),
                    "thoughtful": (1.15, 0.9), "soothing": (1.18, 0.82)}
        if not isinstance(style, str) or style not in delivery:
            raise ServiceError(400, "Unknown voice style.")
        if not self.tts_lock.acquire(blocking=False):
            raise ServiceError(429, "Local synthesis is busy.", retryable=True)
        try:
            voice = self.load_voice()
            output = io.BytesIO()
            with wave.open(output, "wb") as audio:
                from piper import SynthesisConfig
                speed, volume = delivery[style]
                voice.synthesize_wav(text, audio, SynthesisConfig(length_scale=speed, volume=volume))
            result = output.getvalue()
            if len(result) > 16 * 1024 * 1024:
                raise ServiceError(413, "Synthesized speech is too long.")
            return result
        finally:
            self.tts_lock.release()


class Handler(BaseHTTPRequestHandler):
    def setup(self):
        super().setup()
        self.connection.settimeout(100)

    def log_message(self, format, *args):
        # Do not write headers, audio or conversations to logs.
        LOG.info("%s %s", self.command, self.path.split("?")[0])

    def send_body(self, status, body, content_type="application/json; charset=utf-8"):
        try:
            self.send_response(status)
            self.send_header("Content-Type", content_type)
            self.send_header("Content-Length", str(len(body)))
            self.send_header("Cache-Control", "no-store")
            self.end_headers()
            self.wfile.write(body)
        except (ConnectionError, TimeoutError):
            self.close_connection = True

    def send_json(self, status, value):
        self.send_body(status, json.dumps(value, ensure_ascii=False).encode("utf-8"))

    def stream_chat(self, data):
        self.send_response(200)
        self.send_header("Content-Type", "text/event-stream; charset=utf-8")
        self.send_header("Cache-Control", "no-store")
        self.send_header("X-Accel-Buffering", "no")
        self.send_header("Connection", "close")
        self.end_headers()
        self.close_connection = True

        def emit(value):
            self.wfile.write(("data: " + json.dumps(value, ensure_ascii=False) + "\n\n").encode("utf-8"))
            self.wfile.flush()

        published = ""
        def publish(text):
            nonlocal published
            emit({"delta": text[len(published):]})
            published = text

        emit({"status": "thinking"})
        try:
            result = self.server.service.chat(data, on_reply=publish)
            emit({"result": json.loads(result)})
        except ServiceError as exc:
            emit({"error": exc.message, "retryable": exc.retryable})
        except (ConnectionError, TimeoutError):
            return
        except Exception as exc:
            LOG.error("Streaming request failed: %s", type(exc).__name__)
            emit({"error": "Reply generation failed; please try again.", "retryable": False})

    def authorized(self):
        # No browser origins are allowed to consume this local service.
        if self.headers.get("Origin"):
            raise ServiceError(403, "Browser origins are not allowed.")
        token = self.server.access_token
        if token and not hmac.compare_digest(self.headers.get("Authorization", ""), "Bearer " + token):
            raise ServiceError(401, "Invalid service access token.")

    def do_GET(self):
        try:
            self.authorized()
            if self.path != "/health":
                raise ServiceError(404, "Unknown route.")
            self.send_json(200, {"status": "ok", "asr_loaded": self.server.service.model is not None,
                                 "chat_configured": bool(os.environ.get("DEEPSEEK_API_KEY")),
                                 "tts_configured": self.server.service.tts_model_path.is_file(),
                                 "tts_loaded": self.server.service.voice is not None, "tts_provider": "piper"})
        except ServiceError as exc:
            self.send_json(exc.status, {"error": exc.message, "retryable": exc.retryable})

    def do_POST(self):
        try:
            self.authorized()
            route = urllib.parse.urlsplit(self.path)
            if route.path not in ("/transcribe", "/v1/chat/completions", "/tts"):
                raise ServiceError(404, "Unknown route.")
            try:
                length = int(self.headers.get("Content-Length", "0"))
            except ValueError:
                raise ServiceError(400, "Invalid Content-Length.")
            if not 0 < length <= MAX_BODY:
                raise ServiceError(413, "Request body must be between 1 byte and 4 MiB.")
            body = self.rfile.read(length)
            if len(body) != length:
                raise ServiceError(400, "Truncated request.")
            if route.path == "/transcribe":
                language = urllib.parse.parse_qs(route.query).get("language", ["auto"])[0]
                mode = urllib.parse.parse_qs(route.query).get("mode", ["speech"])[0]
                if mode not in ("speech", "wake"):
                    raise ServiceError(400, "Unknown transcription mode.")
                result = self.server.service.transcribe(body, language, wake=True) if mode == "wake" else self.server.service.transcribe(body, language)
                self.send_json(200, result)
                return
            try:
                data = json.loads(body)
            except (ValueError, UnicodeDecodeError):
                raise ServiceError(400, "Invalid JSON.")
            if not isinstance(data, dict):
                raise ServiceError(400, "Expected a JSON object.")
            if route.path == "/v1/chat/completions":
                if data.get("stream") is True:
                    self.stream_chat(data)
                else:
                    self.send_body(200, self.server.service.chat(data))
            else:
                self.send_body(200, self.server.service.tts(data), "audio/wav")
        except ServiceError as exc:
            self.send_json(exc.status, {"error": exc.message, "retryable": exc.retryable})
        except (ConnectionError, TimeoutError):
            pass
        except Exception as exc:
            LOG.error("Request failed: %s", type(exc).__name__)
            self.send_json(500, {"error": "Local recognition failed. Check model installation and language."})


def make_server(host, port, service, access_token=""):
    if host not in ("127.0.0.1", "localhost", "::1") and not access_token:
        raise ValueError("Set PACHES_SERVICE_TOKEN before binding to a LAN address.")
    server = ThreadingHTTPServer((host, port), Handler)
    server.service, server.access_token = service, access_token
    return server


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--host", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=8765)
    parser.add_argument("--model", default=os.environ.get("WHISPER_MODEL", "small"))
    parser.add_argument("--device", choices=("cpu", "cuda"), default="cpu")
    parser.add_argument("--compute-type", default="int8")
    parser.add_argument("--download-model", action="store_true", help="Download/cache model, then exit.")
    parser.add_argument("--tts-model", default=None, help="Local Piper ONNX model file.")
    parser.add_argument("--warmup", action="store_true", help="Load cached model before serving.")
    args = parser.parse_args()
    logging.basicConfig(level=logging.INFO, format="%(levelname)s %(message)s")
    service = CompanionService(args.model, args.device, args.compute_type, offline=not args.download_model, tts_model=args.tts_model)
    if args.download_model or args.warmup:
        service.load_model()
    if args.warmup:
        try:
            service.load_voice()
        except Exception as exc:
            LOG.warning("Local synthesis unavailable (%s); recognition and chat remain available.", type(exc).__name__)
    if args.download_model:
        LOG.info("Model cached. Start again without --download-model for offline recognition.")
        return
    server = make_server(args.host, args.port, service, os.environ.get("PACHES_SERVICE_TOKEN", ""))
    LOG.info("Paches service listening on %s:%s", args.host, server.server_port)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()


if __name__ == "__main__":
    main()
