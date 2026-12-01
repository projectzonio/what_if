"""python -X utf8 -I tools/knowledge/test_rag_staleness.py
WI-068: rag-query codeGraphCards must not serve a stale latest-code-graph.json.
Works on a copy of fixtures/staleness in artifacts/tmp (git-ignored), root via WHATIF_CODE_GRAPH_ROOT."""
import json
import os
import shutil
import subprocess
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
FIXTURE = os.path.join(HERE, "fixtures", "staleness")
SCRATCH = os.path.join(REPO, "artifacts", "tmp")

JS = r"""
const q = require(process.argv[1]);
const cards = q.codeGraphCards(process.argv[2], [], 3, null);
console.log(JSON.stringify(cards.map(c => ({symbol: c.symbol, defs: c.definitions.length}))));
"""


class Staleness(unittest.TestCase):
    def setUp(self):
        os.makedirs(SCRATCH, exist_ok=True)
        self.root = tempfile.mkdtemp(dir=SCRATCH, prefix="staleness-")
        shutil.copytree(os.path.join(FIXTURE, "src"), os.path.join(self.root, "src"))
        self.env = dict(os.environ, WHATIF_CODE_GRAPH_ROOT=self.root)

    def tearDown(self):
        shutil.rmtree(self.root, ignore_errors=True)

    def cards(self, query):
        r = subprocess.run(["node", "-e", JS, os.path.join(HERE, "rag-query.js"), query],
                           capture_output=True, text=True, env=self.env, encoding="utf-8")
        self.assertEqual(r.returncode, 0, r.stderr)
        return json.loads(r.stdout.strip().splitlines()[-1]), r.stderr

    def test_missing_fresh_changed_and_new_file(self):
        cards, err = self.cards("Compute")           # no graph yet -> built
        self.assertEqual([c["symbol"] for c in cards], ["Compute"])
        self.assertIn("rebuilt", err)
        cards, err = self.cards("Compute")           # fresh -> no rebuild
        self.assertNotIn("rebuilt", err)
        with open(os.path.join(self.root, "src", "Alpha.cs"), "a", encoding="utf-8") as f:
            f.write("\n// changed\n")
        _, err = self.cards("Compute")               # changed file -> rebuilt
        self.assertIn("rebuilt", err)
        with open(os.path.join(self.root, "src", "Beta.cs"), "w", encoding="utf-8") as f:
            f.write("namespace Fixture { public class Beta { public void Fresh() { } } }\n")
        cards, err = self.cards("Fresh")             # new file -> rebuilt, symbol found
        self.assertIn("rebuilt", err)
        self.assertEqual([c["symbol"] for c in cards], ["Fresh"])


if __name__ == "__main__":
    unittest.main()
