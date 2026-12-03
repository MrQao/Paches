import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

from dialogue_rag import CORPUS, load_records, retrieve, inspiration_messages


class RetrievalTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.db = Path(self.temp.name) / 'corpus.sqlite3'

    def search(self, query, **kwargs):
        return retrieve(query, database=self.db, **kwargs)

    def test_food_absurdity_and_topic_diversity(self):
        rows = self.search('意大利面和混凝土，来点抽象梦话')
        self.assertTrue(rows)
        self.assertEqual(rows[0]['tone'], 'surreal')
        self.assertTrue(any('意大利面' in r['text'] or '面条' in r['text'] for r in rows))
        self.assertEqual(len({r['topic'] for r in rows}), len(rows))

    def test_distress_outweighs_playful_word(self):
        rows = self.search('考试失败了很难过，讲个笑话安慰我')
        self.assertTrue(rows)
        self.assertTrue(all(r['tone'] == 'gentle' for r in rows))

    def test_serious_help_and_no_match_do_not_force_jokes(self):
        self.assertEqual(self.search('我不想活了'), [])
        self.assertEqual(self.search('xyzzy987654'), [])

    def test_recent_verbatim_is_excluded(self):
        first = self.search('意大利面混凝土抽象')[0]
        self.assertNotIn(first['id'], [r['id'] for r in self.search('意大利面混凝土抽象', previous=first['text'])])

    def test_corpus_updates_rebuild_database(self):
        corpus = Path(self.temp.name) / 'data.json'
        data = json.loads(CORPUS.read_text(encoding='utf-8'))
        corpus.write_text(json.dumps(data), encoding='utf-8')
        count = len(load_records(corpus, self.db))
        data['entries'].pop()
        corpus.write_text(json.dumps(data), encoding='utf-8')
        self.assertEqual(len(load_records(corpus, self.db)), count - 1)

    def test_provenance_and_original_are_distinct(self):
        data = json.loads(CORPUS.read_text(encoding='utf-8'))
        ids = {s['id'] for s in data['sources']}
        self.assertEqual(len({r['id'] for r in data['entries']}), len(data['entries']))
        for row in data['entries']:
            self.assertIn(row['source_id'], ids)
            if row['kind'] == 'original':
                self.assertEqual(row['source_id'], 'original')

    def test_unavailable_database_does_not_break_chat(self):
        with patch('dialogue_rag.retrieve', side_effect=OSError('read only')):
            self.assertEqual(inspiration_messages([{'role': 'user', 'content': '讲笑话'}]), [])
