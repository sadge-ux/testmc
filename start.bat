@echo off
cd /d "%~dp0"
py -m pip install -q pillow
py -m gmod2sbox
pause
