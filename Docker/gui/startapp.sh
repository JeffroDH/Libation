#!/bin/sh
/usr/local/bin/libation-gui
exec xterm -title "Libation closed" -e sh -c 'echo "Libation is closed, so libationcli can run now."; echo "Press Enter to open it again."; read -r _'
