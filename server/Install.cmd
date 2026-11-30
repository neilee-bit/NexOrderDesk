@echo off
rem PromoSys Server - double-click to INSTALL or UPDATE (keeps the key, settings and all data).
rem Data folder: D:\PromoSysData (C:\PromoSysData on a PC without a D: drive). Other folders: see install-server.ps1.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install-server.ps1"
