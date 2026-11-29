@echo off
rem PromoSys Server - double-click to install with the default folders (C:\PromoSysData). For other folders use install-server.ps1.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install-server.ps1"
