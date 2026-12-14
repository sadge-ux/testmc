import sys

from .cli import main

if len(sys.argv) > 1:
    sys.exit(main())
from .gui import run

run()
