@echo off
setlocal EnableExtensions
set PYTHONIOENCODING=utf-8
set PYTHONUTF8=1
title 序章中控-升级版
cd /d "%~dp0scripts"
python central_control_gui.py
if errorlevel 1 pause
