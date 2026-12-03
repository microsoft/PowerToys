# What's my IP — look up this PC's public IP. Metadata lives in the sibling
# whats-my-ip.ps1.tool.json descriptor (an MCP Tool). The dialog works for hotkeys;
# the text result lets consumers such as Command Palette display the address themselves.

$ErrorActionPreference = 'Stop'

try {
    $ip = (Invoke-RestMethod -Uri 'https://api.ipify.org?format=json' -TimeoutSec 10).ip
    if ([string]::IsNullOrWhiteSpace($ip)) { throw 'The lookup returned no IP address.' }
    $message = "Your public IP address is:`n`n$ip"
} catch {
    $ip = $null
    $message = "Could not determine your public IP address.`n`n$($_.Exception.Message)"
}

Add-Type -Namespace PS -Name Native -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
public static extern int MessageBox(System.IntPtr hWnd, string text, string caption, uint type);
'@

# MB_SYSTEMMODAL | MB_SETFOREGROUND | MB_TOPMOST keeps the result reliably on top.
[PS.Native]::MessageBox([System.IntPtr]::Zero, $message, "What's my IP", 0x00051000) | Out-Null

if ([string]::IsNullOrWhiteSpace($ip)) {
    [Console]::Error.WriteLine($message)
    exit 1
}
Write-Output $ip
