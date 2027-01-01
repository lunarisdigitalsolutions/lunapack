#!/bin/sh
set -e
pwsh -NoProfile -File ./lint.ps1 -Scope staged
