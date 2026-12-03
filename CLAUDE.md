# VN Library

## Release: desktop shortcut

After every successful Windows release publish (`dotnet publish src/VNLibrary -c Release -r win-x64 --self-contained true -o publish/VNLibrary-win-x64`):

1. Verify that `C:\Claude Projects\VN\publish\VNLibrary-win-x64\VNLibrary.exe` exists.
2. Create or update the desktop shortcut `VN Library.lnk` (always this exact name) in the real Windows Desktop folder, resolved with `[Environment]::GetFolderPath("Desktop")` so a OneDrive-redirected Desktop is handled:
   - Target: the published `VNLibrary.exe`
   - Working directory: the folder containing the EXE
   - Icon: the EXE
3. If publishing fails or the EXE is missing, leave the existing shortcut untouched.
4. Report the shortcut path in the release summary.

## Language

Always respond in English when working on VN Library, even when the user writes feedback in Russian or another language. This covers progress updates, questions, and final summaries.
