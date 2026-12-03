@echo off
rem Emergency: give the real gamepad back to games if RStickMouse was killed while it was hiding it.
rem Removes only the HidHide entries RStickMouse added and restarts the gamepad. Asks for admin rights.
"%~dp0bin\RStickMouse.exe" --restore
