\# WestFishing 1.8 — Far Far West



Automated fishing tool for \*\*Far Far West\*\*.



> ⚠️ Use only in your own lobby. You are responsible for using this tool.



\## Requirements



\- Windows 10 or 11

\- 64-bit operating system

\- .NET is included in the build; no separate installation is required



\## Installation



1\. Close any previously opened \*\*WestFishing\*\* windows.

2\. Extract the archive to any folder.

3\. Run `WestFishing.exe`.



\## Game Settings



For correct operation, use the following settings:



\- Set the game interface language to \*\*Russian\*\*

\- Enable \*\*borderless windowed mode\*\*

\- For the first test, use a resolution of \*\*1920×1080\*\*

\- Use the \*\*default interface scale\*\*

\- Disable any overlays displayed above the game window



\## Usage



1\. Join your own lobby.

2\. Equip a fishing rod.

3\. Aim it at the water.

4\. Press \*\*Ctrl+Shift+F9\*\* while the game window is focused.



The \*\*“Fish”\*\* prompt may not appear — this is normal.



\## Controls



| Action | Result |

|---|---|

| `Ctrl+Shift+F9` | Start auto-fishing |

| `Ctrl+Shift+F9` again | Stop auto-fishing |

| Switch to another application | Stop the fishing loop |

| Close the console window | Exit the program |



Sound notifications:



\- \*\*Two ascending notes\*\* — auto-fishing has started

\- \*\*Two descending notes\*\* — auto-fishing has stopped



\## How It Works



The tool:



\- Casts the line using the \*\*left mouse button\*\*

\- Sets the hook when a bite is detected

\- Moves the cursor to follow the red or green ring

\- Presses the \*\*right mouse button\*\* one second after a catch is confirmed

\- Casts again one second later

\- Waits one second and casts again if the fish escapes



If the loop stops, the last line in the console displays the current stage.



\## Troubleshooting



\### The cast is visible, but the hook is not set



\- Make sure the game audio is played through the default Windows audio device.

\- For the first test, reduce the volume of music and other applications.



\### Prompts are not recognized



\- Make sure the game interface language is set to \*\*Russian\*\*

\- Make sure the game is running in \*\*borderless windowed mode\*\*

\- Remove any overlays displayed above the game window



\## Privacy



\- Screen and audio capture run \*\*only while auto-fishing is enabled\*\*

\- Frames and audio are processed in memory

\- The program does \*\*not\*\* save captured data to disk

\- The program does \*\*not\*\* send captured data over the network



\## Testing Status



\- Prompt recognition has been tested using a game recording and an additional screenshot

\- Screen capture and mouse behavior in a running game still need to be confirmed on Windows

