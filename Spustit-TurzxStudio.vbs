Set fso = CreateObject("Scripting.FileSystemObject")
Set sh = CreateObject("WScript.Shell")
scriptDir = fso.GetParentFolderName(WScript.ScriptFullName)
dllPath = scriptDir & "\bin\Release\net8.0-windows10.0.19041.0\TurzxStudio.dll"
If Not fso.FileExists(dllPath) Then
    MsgBox "TurzxStudio is not built yet. Run 'dotnet build -c Release' first.", vbExclamation, "Turzx Studio"
    WScript.Quit 1
End If
sh.Run "dotnet """ & dllPath & """", 0, False
