"""Punkt startowy dla gmod2sbox.exe: bez argumentów otwiera okienko."""
import os
import sys

# exe bez konsoli nie ma stdout - bez tego print() wywala program.
# utf-8 jest konieczne: domyślne kodowanie Windows nie ma polskich liter.
if sys.stdout is None:
    sys.stdout = open(os.devnull, "w", encoding="utf-8")
if sys.stderr is None:
    sys.stderr = open(os.devnull, "w", encoding="utf-8")
for stream in (sys.stdout, sys.stderr):
    if hasattr(stream, "reconfigure"):
        stream.reconfigure(errors="replace")

if len(sys.argv) > 1:
    from gmod2sbox.cli import main
    sys.exit(main())

from gmod2sbox.gui import run
run()
