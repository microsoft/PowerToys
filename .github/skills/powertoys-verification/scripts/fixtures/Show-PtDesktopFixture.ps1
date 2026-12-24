param([Parameter(Mandatory)][string]$StateDirectory,[string]$InputLanguage)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\..\pt-file-io.ps1"
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$originalInputLanguage = [Windows.Forms.InputLanguage]::CurrentInputLanguage
$selectedInputLanguage = $null
if ($InputLanguage) {
    $matches = @([Windows.Forms.InputLanguage]::InstalledInputLanguages | Where-Object { $_.Culture.Name -ceq $InputLanguage })
    if ($matches.Count -ne 1) { throw 'InputLanguage must identify exactly one already installed keyboard layout.' }
    $selectedInputLanguage = $matches[0]
}
[Windows.Forms.Application]::EnableVisualStyles()
$form = [Windows.Forms.Form]::new()
$form.Text = "PowerToys helper fixture $([IO.Path]::GetFileName($StateDirectory))"
$form.StartPosition = 'Manual'
$form.Location = [Drawing.Point]::new(200,200)
$form.Size = [Drawing.Size]::new(620,340)
$form.ImeMode = 'Disable'
$edit = [Windows.Forms.TextBox]::new()
$edit.Name = 'FixtureInput'
$edit.AccessibleName = 'Fixture input'
$edit.Multiline = $true
$edit.Dock = 'Fill'
$edit.ImeMode = 'Disable'
$edit.Add_KeyDown({
    [pscustomobject]@{ key = [int]$_.KeyCode; down = $true; ticks = [Diagnostics.Stopwatch]::GetTimestamp() } |
        ConvertTo-Json -Compress | Add-Content -LiteralPath "$StateDirectory\keys.jsonl"
})
$edit.Add_KeyUp({
    [pscustomobject]@{ key = [int]$_.KeyCode; down = $false; ticks = [Diagnostics.Stopwatch]::GetTimestamp() } |
        ConvertTo-Json -Compress | Add-Content -LiteralPath "$StateDirectory\keys.jsonl"
    [IO.File]::WriteAllText("$StateDirectory\text.txt", $edit.Text)
})
$form.Controls.Add($edit)
$other = [Windows.Forms.Form]::new()
$other.Text = 'Second helper window - same process'
$other.StartPosition = 'Manual'
$other.Location = [Drawing.Point]::new(850,200)
$other.Size = [Drawing.Size]::new(420,240)
$form.Add_Shown({
    $other.Show()
    $form.Activate()
    if ($selectedInputLanguage) { [Windows.Forms.InputLanguage]::CurrentInputLanguage = $selectedInputLanguage }
    $edit.Focus()
    $ready = [pscustomobject]@{
        hwnd = $form.Handle.ToInt64(); otherHwnd = $other.Handle.ToInt64()
        processId = $PID; stopwatchFrequency = [Diagnostics.Stopwatch]::Frequency
        originalInputLanguage = $originalInputLanguage.Handle.ToInt64()
        inputLanguage = [Windows.Forms.InputLanguage]::CurrentInputLanguage.Handle.ToInt64()
        inputCulture = [Windows.Forms.InputLanguage]::CurrentInputLanguage.Culture.Name
    } | ConvertTo-Json
    Write-PtAtomicText -Path "$StateDirectory\ready.json" -Content $ready -Create
})
try { [Windows.Forms.Application]::Run($form) }
finally {
    try {
        if ($selectedInputLanguage) {
            [Windows.Forms.InputLanguage]::CurrentInputLanguage = $originalInputLanguage
            $restored = [pscustomobject]@{
                original = $originalInputLanguage.Handle.ToInt64()
                actual = [Windows.Forms.InputLanguage]::CurrentInputLanguage.Handle.ToInt64()
            } | ConvertTo-Json
            Write-PtAtomicText -Path "$StateDirectory\input-language-restored.json" -Content $restored
        }
    } finally {
        $other.Dispose(); $form.Dispose()
    }
}
