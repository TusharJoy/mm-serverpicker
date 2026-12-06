#!/bin/bash

# Add execute permission and run ServerPicker+ cleanly while preserving desktop session environment variables.
# Do NOT invoke directly with `sudo ./ServerPickerPlus` because xdg-open / tray integration require user env vars.

sudo chmod +x ServerPickerPlus

./ServerPickerPlus "$@"
