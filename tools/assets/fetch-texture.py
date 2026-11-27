#!/usr/bin/env python
"""fetch-texture.py (RG-147): see fetch_texture.py. python -X utf8 tools/assets/fetch-texture.py <asset-folder>"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from fetch_texture import main  # noqa: E402

if __name__ == "__main__":
    sys.exit(main(sys.argv))
