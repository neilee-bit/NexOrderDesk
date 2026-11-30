@echo off
rem PromoSys Server PC - restart for maintenance (Shut down / Restart are hidden in the Start menu on this PC).
rem The PromoSys Server starts again by itself after the restart. To switch the PC off completely: "shutdown /s /t 0".
net session >nul 2>&1 || (powershell -NoProfile -Command "Start-Process '%~f0' -Verb RunAs" & exit /b)
echo The PromoSys Server PC restarts in 60 seconds. Files the office saves meanwhile wait on their PCs and are sent afterwards.
echo To cancel: run   shutdown /a
shutdown /r /t 60 /c "PromoSys Server maintenance restart"
pause
