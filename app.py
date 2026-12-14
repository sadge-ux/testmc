"""Punkt startowy dla gmod2sbox.exe: bez argumentów otwiera okienko."""
import os
import sys

# exe bez konsoli nie ma stdout - bez tego print() wywala program
if sys.stdout is None:
    sys.stdout = open(os.devnull, "w")
if sys.stderr is None:
    sys.stderr = open(os.devnull, "w")

if len(sys.argv) > 1:
    from gmod2sbox.cli import main
    sys.exit(main())

from gmod2sbox.gui import run
run()
