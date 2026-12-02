"""python -X utf8 -I tools/knowledge/test_rag_symbol_rank.py
WI-071: a bare C# type name in the query boosts chunks of the defining file.
Synthetic index + graph passed straight to rag-query.js search(): no repo state needed."""
import json
import os
import subprocess
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))

JS = r"""
const q = require(process.argv[1]);
const [query, symbols] = [process.argv[2], JSON.parse(process.argv[3])];
const chunk = (id, path, s, e, text) => ({ id, sourcePath: path, section: 's', startLine: s, endLine: e, text, kind: 'md' });
const chunks = [
  chunk('a', 'docs/task.md', 1, 5, 'Widget Widget Widget Widget task note'),
  chunk('b', 'docs/brief.md', 1, 5, 'Widget Widget Widget brief'),
  chunk('c', 'src/Widget.cs', 1, 10, 'using System;'),
  chunk('d', 'src/Widget.cs', 11, 40, 'public class Widget { }'),
  chunk('e', 'src/Widget.cs', 80, 90, 'other file part'),
];
const postings = { widget: [[0, 4], [1, 3], [3, 1]] };
const ragIndex = {
  chunks, graph: null, stats: { avgDocLength: 5 },
  index: { postings, documentFrequency: { widget: 3 }, docLengths: [5, 5, 5, 5, 5] },
};
const graph = { symbols };
const out = q.search(ragIndex, query, 5, { graph: false, symbolGraph: graph, excerptChars: 50 });
console.log(JSON.stringify(out.map(r => [r.id, r.matchedTerms.includes('symbol:definition')])));
"""

TYPE = {"kind": "class", "name": "Widget", "file": "src/Widget.cs", "line": 12, "endLine": 40}


def rank(query, symbols):
    r = subprocess.run(["node", "-e", JS, os.path.join(HERE, "rag-query.js"), query, json.dumps(symbols)],
                       capture_output=True, text=True, encoding="utf-8")
    assert r.returncode == 0, r.stderr
    return json.loads(r.stdout.strip().splitlines()[-1])


class SymbolRank(unittest.TestCase):
    def test_bare_type_name_puts_definition_first_case_insensitive(self):
        for q in ("Widget", "widget"):
            out = rank(q, [TYPE])
            self.assertEqual(out[0], ["d", True], out)
            self.assertNotIn("c", [x[0] for x in out if x[1]])   # lines 1-10 do not overlap the definition
            self.assertNotIn("e", [x[0] for x in out if x[1]])

    def test_without_graph_symbol_bm25_order_stays(self):
        out = rank("Widget", [])
        self.assertEqual(out[0][0], "a")
        self.assertFalse(any(x[1] for x in out))

    def test_method_and_long_query_get_no_bonus(self):
        method = dict(TYPE, kind="method")
        self.assertFalse(any(x[1] for x in rank("Widget", [method])))
        self.assertFalse(any(x[1] for x in rank("Widget task note brief", [TYPE])))


if __name__ == "__main__":
    unittest.main()
