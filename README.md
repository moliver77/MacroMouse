# MacroMouse

A compact, always-on-top Windows click recorder. A second launch restores the running window in the same Windows session.

## Record and play

- Toggle Record with **Ctrl+R**. MacroMouse captures button presses and releases, absolute screen positions and elapsed time between events. It skips pointer paths and clicks on its controls.
- Toggle Play with **Ctrl+P**. **Looping is on at startup.** Turn off the green infinity symbol to enter a finite repeat count. Playback begins only when requested.
- Use the keyboard button to change or clear either global shortcut. Check the tooltip for the current binding. Global shortcuts can override shortcuts in other apps.
- Expand the table to edit the delay until the next event in milliseconds or the coordinates as `X, Y`. Negative coordinates are supported. A press and release are separate rows.

Open only recordings you trust. Playback clicks whatever occupies the saved positions. Check the screen layout and target windows first. Windows can block input to elevated windows.

## Files

Save and Open use JSON recordings with the .mouse extension. Open also supports legacy .macro.json files. Motion samples in older files are discarded while their elapsed time is retained between button events. Hotkeys are stored in %LOCALAPPDATA%\MacroMouse\hotkeys.json.

## Build and test

Use Windows with the .NET 10 SDK. The framework-dependent output requires the .NET 10 Windows Desktop Runtime. Keep the executable and its generated companion files together.

~~~powershell
dotnet build -c Release -o bin\Optimized
dotnet bin\Optimized\MacroMouse.dll --test
~~~

The test suite requires an interactive Windows desktop. It uses hidden windows, temporary hotkeys and files, and simulated playback. Exit code 0 indicates success. A nonzero check number corresponds to a return statement in Tests.cs.
