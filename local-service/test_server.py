import io
import json
import os
import ssl
import threading
import unittest
import urllib.error
import urllib.request
import wave
from types import SimpleNamespace
from pathlib import Path
from unittest.mock import Mock, patch

from server import CompanionService, NoProviderRedirects, ServiceError, clean_transcription, make_server, upstream, validate_messages, validate_wav


def wav_bytes(frames=1600, silent=False):
    stream = io.BytesIO()
    with wave.open(stream, "wb") as audio:
        audio.setnchannels(1)
        audio.setsampwidth(2)
        audio.setframerate(16000)
        audio.writeframes(((b"\0\0" if silent else b"\0\x10\0\xf0") * frames)[:frames * 2])
    return stream.getvalue()


class ServiceTests(unittest.TestCase):
    def test_silence_never_loads_or_calls_recognizer(self):
        service = CompanionService()
        with patch.object(service, "load_model") as load:
            for language, wake in (("zh", False), ("auto", False), ("en", True)):
                self.assertEqual(service.transcribe(wav_bytes(silent=True), language, wake)["text"], "")
            load.assert_not_called()
        self.assertTrue(service.asr_lock.acquire(blocking=False))
        service.asr_lock.release()

    def test_promotional_sentence_does_not_discard_real_speech(self):
        for text, expected in (("今天有点累。请关注点赞订阅！", "今天有点累。"),
                               ("请关注点赞订阅！我们去散步吧。", "我们去散步吧。"),
                               ("不要说点赞订阅。今天有点累。", "不要说点赞订阅。今天有点累。")):
            self.assertEqual(clean_transcription([SimpleNamespace(text=text)]), expected)

    def test_standalone_promotional_transcripts_are_ignored(self):
        for text in ("请关注、点赞、订阅！", "请大家点赞订阅我的频道", "谢谢", "你好"):
            expected = "" if "订阅" in text else text
            self.assertEqual(clean_transcription([SimpleNamespace(text=text)]), expected)

    def test_real_speech_mentions_are_preserved(self):
        for text in ("不要说点赞订阅", "为什么会识别出请关注点赞订阅？", "请关注我的身体状况", "我想订阅这个服务"):
            self.assertEqual(clean_transcription([SimpleNamespace(text=text)]), text)

    def test_unreliable_segments_do_not_reach_conversation(self):
        segments = [SimpleNamespace(text="你好", no_speech_prob=0.1, avg_logprob=-0.3, compression_ratio=1),
                    SimpleNamespace(text="请关注点赞订阅", no_speech_prob=0.9),
                    SimpleNamespace(text="噪声", avg_logprob=-1.5),
                    SimpleNamespace(text="重复" * 20, compression_ratio=3)]
        self.assertEqual(clean_transcription(iter(segments)), "你好")

    def test_audio_validation_and_truncation(self):
        validate_wav(wav_bytes())
        for invalid in (b"bad", wav_bytes()[:-10], wav_bytes(0)):
            with self.assertRaises(ServiceError):
                validate_wav(invalid)

    def test_transcription_uses_local_audio_and_language(self):
        service = CompanionService()
        service.model = Mock()
        service.model.transcribe.return_value = (iter([SimpleNamespace(text="你好"), SimpleNamespace(text="朋友")]), SimpleNamespace(language="zh"))
        result = service.transcribe(wav_bytes(), "zh")
        self.assertEqual(result, {"text": "你好朋友", "language": "zh"})
        self.assertEqual(service.model.transcribe.call_args.kwargs["language"], "zh")
        self.assertTrue(service.model.transcribe.call_args.kwargs["vad_filter"])
        self.assertEqual(service.model.transcribe.call_args.kwargs["task"], "transcribe")

    def test_recognizer_busy_and_lock_release_after_failure(self):
        service = CompanionService()
        service.asr_lock.acquire()
        with self.assertRaises(ServiceError) as error:
            service.transcribe(wav_bytes(), "auto")
        self.assertEqual(error.exception.status, 429)
        service.asr_lock.release()

        with patch.object(service, "load_model", side_effect=RuntimeError("missing model")):
            with self.assertRaises(RuntimeError): service.transcribe(wav_bytes(), "auto")
        self.assertTrue(service.asr_lock.acquire(blocking=False))
        service.asr_lock.release()

    def test_wake_recognition_has_a_separate_name_prompt(self):
        service = CompanionService()
        service.model = Mock()
        service.model.transcribe.return_value = (iter([SimpleNamespace(text="Paches.")]), SimpleNamespace(language="en"))
        self.assertEqual(service.transcribe(wav_bytes(), "en", wake=True)["text"], "Paches.")
        self.assertEqual(service.model.transcribe.call_args.kwargs["initial_prompt"], "Paches. Patches.")
        self.assertEqual(service.model.transcribe.call_args.kwargs["task"], "transcribe")

    def test_messages_reject_injection_fields_and_preserve_unicode(self):
        messages = [{"role": "user", "content": '中文\n"quote"\\path', "tool_calls": []}]
        result = validate_messages({"messages": messages})
        self.assertEqual(result[0], {"role": "user", "content": messages[0]["content"]})
        for messages in ([], [{"role": "tool", "content": "x"}], [{"role": "user", "content": None}]):
            with self.assertRaises(ServiceError): validate_messages({"messages": messages})

    def test_deepseek_uses_langchain_and_server_side_key(self):
        plan = {"reply": "你好", "emotion": "happy", "orchestration": "langchain.respond.v1"}
        with patch.dict(os.environ, {"DEEPSEEK_API_KEY": "test-only"}), patch("companion_chain.run_turn", return_value=plan) as run:
            result = json.loads(CompanionService().chat({"messages": [{"role": "user", "content": "Hello"}]}))
            self.assertEqual(run.call_args.args[2], "test-only")
            self.assertEqual(json.loads(result["choices"][0]["message"]["content"]), plan)

    def test_missing_provider_keys_are_explicit(self):
        with patch.dict(os.environ, {}, clear=True):
            with self.assertRaises(ServiceError) as error:
                CompanionService().chat({"messages": [{"role": "user", "content": "Hi"}]})
            self.assertEqual(error.exception.status, 503)
            with self.assertRaises(ServiceError) as error:
                CompanionService(tts_model="does-not-exist.onnx").tts({"text": "Hi"})
            self.assertEqual(error.exception.status, 503)

    def test_local_tts_keeps_unicode_and_returns_wav(self):
        service = CompanionService()
        service.voice = Mock()
        def synthesize(text, audio, config):
            audio.setnchannels(1); audio.setsampwidth(2); audio.setframerate(22050)
            audio.writeframes(b"\0\0" * 2205)
        service.voice.synthesize_wav.side_effect = synthesize
        text = 'Hi "friend"\n你好'
        result = service.tts({"text": text})
        self.assertEqual(service.voice.synthesize_wav.call_args.args[0], text)
        validate_wav(result)
        self.assertTrue(result.startswith(b"RIFF"))

    def test_synthesis_lock_recovers_after_failure(self):
        service = CompanionService()
        service.voice = Mock()
        def fail_after_header(text, audio, config):
            audio.setnchannels(1); audio.setsampwidth(2); audio.setframerate(22050)
            raise RuntimeError("injected failure")
        service.voice.synthesize_wav.side_effect = fail_after_header
        with self.assertRaises(RuntimeError): service.tts({"text": "Hello"})
        self.assertTrue(service.tts_lock.acquire(blocking=False))
        service.tts_lock.release()

    def test_tls_verification_and_redirects(self):
        with patch("server.urllib.request.build_opener") as build:
            build.return_value.open.return_value.__enter__.return_value.read.return_value = b"{}"
            self.assertEqual(upstream("https://api.deepseek.com/chat/completions", {}, {}), b"{}")
            handler = build.call_args.args[1]
            self.assertTrue(handler._context.check_hostname)
            self.assertEqual(handler._context.verify_mode, ssl.CERT_REQUIRED)
            self.assertIsInstance(build.call_args.args[0], NoProviderRedirects)
        with self.assertRaises(ServiceError):
            NoProviderRedirects().redirect_request(None, None, 302, "Moved", {}, "https://elsewhere.invalid")

    def test_transient_errors_retry_but_credentials_and_certificates_do_not(self):
        with patch("server.urllib.request.build_opener") as build:
            for status, expected_retry in ((429, True), (503, True), (401, False)):
                build.return_value.open.side_effect = urllib.error.HTTPError("https://provider", status, "failure", {}, None)
                with self.assertRaises(ServiceError) as error: upstream("https://provider", {}, {})
                self.assertEqual(error.exception.retryable, expected_retry)
            build.return_value.open.side_effect = urllib.error.URLError(ssl.SSLCertVerificationError("bad cert"))
            with self.assertRaises(ServiceError) as error: upstream("https://provider", {}, {})
            self.assertFalse(error.exception.retryable)

    def test_lan_requires_access_token(self):
        with self.assertRaises(ValueError): make_server("0.0.0.0", 0, CompanionService())


class HttpTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.service = Mock()
        cls.service.model = None
        cls.service.voice = None
        cls.service.tts_model_path = Path("missing-model.onnx")
        cls.service.transcribe.return_value = {"text": "你好", "language": "zh"}
        cls.server = make_server("127.0.0.1", 0, cls.service, "local-test-token")
        cls.thread = threading.Thread(target=cls.server.serve_forever, daemon=True)
        cls.thread.start()
        cls.base = "http://127.0.0.1:" + str(cls.server.server_port)

    @classmethod
    def tearDownClass(cls):
        cls.server.shutdown()
        cls.server.server_close()
        cls.thread.join()

    def request(self, path, body=None, token=True, **headers):
        if token: headers["Authorization"] = "Bearer local-test-token"
        request = urllib.request.Request(self.base + path, body, headers)
        try:
            with urllib.request.urlopen(request) as response:
                return response.status, response.read()
        except urllib.error.HTTPError as error:
            return error.code, error.read()

    def test_health_and_authentication(self):
        status, data = self.request("/health")
        self.assertEqual(status, 200)
        self.assertEqual(json.loads(data)["status"], "ok")
        self.assertEqual(self.request("/health", token=False)[0], 401)
        self.assertEqual(self.request("/health", Origin="https://example.com")[0], 403)

    def test_http_transcription_unicode(self):
        status, data = self.request("/transcribe?language=zh", wav_bytes(), **{"Content-Type": "audio/wav"})
        self.assertEqual(status, 200)
        self.assertEqual(json.loads(data)["text"], "你好")
        self.service.transcribe.assert_called_with(wav_bytes(), "zh")

    def test_busy_request_can_recover(self):
        self.service.transcribe.side_effect = ServiceError(429, "Busy", retryable=True)
        try:
            status, body = self.request("/transcribe", wav_bytes())
            self.assertEqual(status, 429)
            self.assertTrue(json.loads(body)["retryable"])
        finally:
            self.service.transcribe.side_effect = None
        self.assertEqual(self.request("/transcribe", wav_bytes())[0], 200)

    def test_stream_flushes_chinese_reply_before_completion(self):
        release = threading.Event()
        def generate(data, on_reply):
            on_reply("你好，先听我说。")
            if not release.wait(5):
                raise RuntimeError("Client did not receive preview in time")
            return json.dumps({"choices": []}).encode()
        request = urllib.request.Request(self.base + "/v1/chat/completions",
            json.dumps({"stream": True}).encode(),
            {"Authorization": "Bearer local-test-token", "Content-Type": "application/json"})
        with patch.object(self.service, "chat", side_effect=generate):
            try:
                with urllib.request.urlopen(request, timeout=3) as response:
                    self.assertIn("text/event-stream", response.headers["Content-Type"])
                    self.assertIn(b'thinking', response.readline())
                    self.assertEqual(response.readline(), b"\n")
                    preview = json.loads(response.readline().decode()[6:])
                    self.assertEqual(preview["delta"], "你好，先听我说。")
                    release.set()
                    self.assertIn(b'"result"', response.read())
            finally:
                release.set()

    def test_stream_errors_are_sse_events(self):
        with patch.object(self.service, "chat", side_effect=ServiceError(429, "Busy", True)):
            status, body = self.request("/v1/chat/completions", b'{"stream":true}')
        self.assertEqual(status, 200)
        events = [json.loads(line[6:]) for line in body.decode().splitlines() if line.startswith("data: ")]
        self.assertEqual(events[-1], {"error": "Busy", "retryable": True})

    def test_bad_json_and_unknown_routes(self):
        self.assertEqual(self.request("/tts", b"{")[0], 400)
        self.assertEqual(self.request("/tts", b"[]")[0], 400)
        self.assertEqual(self.request("/unknown", b"x")[0], 404)


if __name__ == "__main__":
    unittest.main()
