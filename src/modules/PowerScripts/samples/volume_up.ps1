# Volume Up — raise the system volume. Metadata lives in the sibling volume_up.ps1.tool.json
# descriptor (an MCP Tool). A "system" PowerScript (no file input): assign it to a hotkey in
# Keyboard Manager. Sends the system "Volume Up" media key a few times.

Add-Type -Namespace PowerScripts -Name MediaKeys -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "keybd_event", ExactSpelling = true)]
public static extern void KeyEvent(byte key, byte scanCode, uint flags, System.UIntPtr extraInfo);
'@

$volumeUp = 0xAF
$extendedKey = 0x01
$keyUp = 0x02
for ($i = 0; $i -lt 4; $i++) {
    [PowerScripts.MediaKeys]::KeyEvent($volumeUp, 0, $extendedKey, [UIntPtr]::Zero)
    [PowerScripts.MediaKeys]::KeyEvent($volumeUp, 0, ($extendedKey -bor $keyUp), [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 40
}

'Volume raised.'
