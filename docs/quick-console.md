<!-- SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->
<!-- SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later -->

# Quick console

Click the CPU chip to open a blank multiline editor on the right half of
the monitor, halfway down the usable desktop. The 145 ms slide respects
Windows animation settings. The [CPU icon](https://useanimations.com/icons/cpu)
uses the same offline SVG player as Search. A custom horizontal menu layout
can include `"console"` in its right region.

Enter adds a line. Copy anything you want to keep before pressing Escape,
clicking the chip again or switching away. Closing clears the editor.
There is no command execution, history or automatic clipboard copy.

## Local dictation on Windows 11

The desktop runs independently of the experimental speech package.
Opening the console automatically starts the microphone when the helper
and model are ready. Click the listening indicator to stop or restart.
Final phrases are inserted at the caret or replace selected text.
The helper uses the default recording device and sends only recognized
text and status to the desktop through a private process pipe.

For a development test, use an x64 Windows 11 24H2 or newer desktop with
Developer Mode enabled, the repository's .NET 10 SDK and PowerShell 7.
From a stable checkout in the signed-in user's desktop session, run

```powershell
pwsh -File .\experimental\PlanB.Speech\Test-Speech.ps1
```

This publishes a self-contained helper with the pinned experimental Windows
App SDK AI package, registers a loose MSIX development package for this
user and checks the model without opening the microphone. Keep the output
folder in place while registered. If the result is `NotReady`, explicitly
request the optional Windows Update model download with

```powershell
pwsh -File .\experimental\PlanB.Speech\Test-Speech.ps1 -InstallModel
```

If unsupported, continue using the keyboard. For microphone failures, check
Windows microphone access for desktop apps and the default input device.
For a missing helper, check the PlanB.Speech.exe app execution alias.
To remove the development registration, run

```powershell
Get-AppxPackage PlanB.Speech.Experimental | Remove-AppxPackage
```

[Microsoft's speech guidance](https://learn.microsoft.com/en-us/windows/ai/apis/speech-recognition)
describes the NPU and CPU paths, experimental limitations and model lifecycle.
The helper is separate from the desktop installer and intended for testing.
