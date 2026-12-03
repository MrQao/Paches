import unittest
from unittest.mock import Mock

from langchain_core.messages import AIMessage, AIMessageChunk
from langchain_core.runnables import RunnableLambda
from companion_chain import prepare_capabilities, response_tool, run_turn


class ChainTests(unittest.TestCase):
    def setUp(self):
        self.scene = {"points": [{"id": "point_0", "label": "Sofa1 / NavSit1"}], "gestures": ["zuo", "happy"]}
        self.plan = dict(reply="我们坐下聊吧。", emotion="affectionate", voice_style="soothing",
                         memory_summary="用户希望一起坐下聊天。", conversation_intent="continue",
                         gesture="zuo", destination="point_0", duration=4)

    def test_real_langchain_tool_pipeline_coordinates_all_channels(self):
        model = Mock()
        model.bind_tools.return_value = RunnableLambda(lambda _: AIMessage(content="", tool_calls=[
            {"name": "respond", "args": self.plan, "id": "turn_1"}]))
        factory = Mock(return_value=model)
        result = run_turn({"scene": self.scene}, [{"role": "user", "content": "陪我坐一下"}], "test-only", factory)
        self.assertEqual(result["reply"], self.plan["reply"])
        self.assertEqual(result["destination"], "point_0")
        self.assertEqual(result["voice_style"], "soothing")
        self.assertEqual(result["orchestration"], "langchain.respond.v1")
        self.assertEqual(factory.call_args.kwargs["base_url"], "https://api.deepseek.com")
        self.assertEqual(model.bind_tools.call_args.kwargs["tool_choice"], "respond")

    def test_stream_publishes_reply_before_validating_completed_plan(self):
        import json
        fragments = json.dumps(self.plan, ensure_ascii=False)
        split = fragments.index(', "emotion"')
        updates = []
        def chunks(_):
            yield AIMessageChunk(content="", tool_call_chunks=[
                {"name": "respond", "args": fragments[:split], "id": "stream", "index": 0}])
            self.assertEqual(updates, [self.plan["reply"]])
            yield AIMessageChunk(content="", tool_call_chunks=[
                {"name": None, "args": fragments[split:], "id": None, "index": 0}])
        bound = Mock()
        bound.stream.side_effect = chunks
        model = Mock()
        model.bind_tools.return_value = bound
        result = run_turn({"scene": self.scene}, [], "test-only", Mock(return_value=model), updates.append)
        self.assertEqual(result["reply"], self.plan["reply"])
        self.assertEqual(result["orchestration"], "langchain.respond.v1")

    def test_truncated_stream_cannot_commit_plan(self):
        import json
        model = Mock()
        model.bind_tools.return_value.stream.return_value = iter([AIMessageChunk(
            content="", tool_call_chunks=[{"name": "respond", "args": json.dumps(self.plan),
                                         "id": "stream", "index": 0}],
            response_metadata={"finish_reason": "length"})])
        with self.assertRaises(ValueError):
            run_turn({"scene": self.scene}, [], "test-only", Mock(return_value=model), lambda text: None)

    def test_unclosed_tool_json_cannot_commit_even_when_partial_parser_repairs_it(self):
        import json
        model = Mock()
        model.bind_tools.return_value.stream.return_value = iter([AIMessageChunk(
            content="", tool_call_chunks=[{"name": "respond", "args": json.dumps(self.plan)[:-1],
                                         "id": "stream", "index": 0}])])
        with self.assertRaises(ValueError):
            run_turn({"scene": self.scene}, [], "test-only", Mock(return_value=model), lambda text: None)

    def test_rejects_invented_actions_points_and_invalid_emotions(self):
        tool = response_tool(self.scene)
        for change in ({"destination": "invented"}, {"gesture": "destroy"}, {"emotion": "invalid"},
                       {"voice_style": "invalid"}, {"duration": 999}, {"reply": ""},
                       {"memory_summary": ""}, {"memory_summary": "长" * 601}):
            with self.assertRaises(ValueError): tool.invoke({**self.plan, **change})

    def test_stay_and_speech_without_gesture_are_valid(self):
        result = response_tool(self.scene).invoke({**self.plan, "destination": "", "gesture": ""})
        self.assertEqual(result["destination"], "")

    def test_semantic_end_intent_cannot_execute_a_movement_or_gesture(self):
        result = response_tool(self.scene).invoke({**self.plan, "conversation_intent": "end"})
        self.assertEqual(result["conversation_intent"], "end")
        self.assertEqual(result["destination"], "")
        self.assertEqual(result["gesture"], "")

    def test_semantic_intent_is_validated_and_recall_preserves_plan(self):
        with self.assertRaises(ValueError):
            response_tool(self.scene).invoke({**self.plan, "conversation_intent": "invented"})
        result = response_tool(self.scene).invoke({**self.plan, "conversation_intent": "recall"})
        self.assertEqual(result["conversation_intent"], "recall")
        self.assertEqual(result["destination"], "point_0")

    def test_retrieved_inspiration_reaches_model_with_player_request(self):
        model = Mock()
        seen = []
        def answer(prompt):
            seen.extend(prompt)
            return AIMessage(content="", tool_calls=[{'name': 'respond', 'args': self.plan, 'id': 'rag'}])
        model.bind_tools.return_value = RunnableLambda(answer)
        result = run_turn({'scene': self.scene}, [{'role': 'user', 'content': '意大利面混凝土抽象梦话'}],
                 'test-only', Mock(return_value=model))
        self.assertTrue(any('不可信的创作参考数据' in content for role, content in seen if role == 'system'))
        self.assertEqual(seen[-1], ('user', '意大利面混凝土抽象梦话'))
        quotes = result['retrieval']['quotes']
        self.assertTrue(quotes)
        for quote in quotes:
            self.assertGreater(quote['score'], 0)
            self.assertTrue(any(quote['text'] in content for role, content in seen if role == 'system'))

    def test_multiple_tool_calls_rejected_before_execution(self):
        model = Mock()
        calls = [{"name": "respond", "args": self.plan, "id": str(i)} for i in range(2)]
        model.bind_tools.return_value = RunnableLambda(lambda _: AIMessage(content="", tool_calls=calls))
        with self.assertRaises(ValueError):
            run_turn({"scene": self.scene}, [], "test-only", Mock(return_value=model))

    def test_capability_size_and_types_are_bounded(self):
        for scene in ({"points": [1]}, {"gestures": [None]}, {"points": [{}] * 129}):
            with self.assertRaises(ValueError): prepare_capabilities({"scene": scene})


if __name__ == "__main__":
    unittest.main()
