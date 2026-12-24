# Copyright (c) Microsoft Corporation
# Licensed under the MIT license.

param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Title,
    [int]$Left = 0,
    [int]$Top = 0,
    [ValidateRange(10, 1800)][int]$LifetimeSeconds = 600
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class RulerFixtureDpi {
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
}
'@
$previous = [RulerFixtureDpi]::SetThreadDpiAwarenessContext([IntPtr](-4))
if (!$previous.ToInt64()) { throw 'Cannot establish physical coordinates.' }
$form = [Windows.Forms.Form]::new()
$timer = [Windows.Forms.Timer]::new()
$strip = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(243,243,243))
try {
    $form.FormBorderStyle = 'None'
    $form.AutoScaleMode = 'None'
    $form.StartPosition = 'Manual'
    $form.Bounds = [Drawing.Rectangle]::new($Left,$Top,840,620)
    $form.Text = $Title
    $form.BackColor = [Drawing.Color]::DarkGray
    $form.Tag = 100
    $form.Add_Paint({
        param($sender,$eventArgs)
        $g = $eventArgs.Graphics
        $g.FillRectangle([Drawing.Brushes]::White,1,1,140,110)
        $g.FillRectangle([Drawing.Brushes]::White,240,250,160,96)
        $g.FillRectangle([Drawing.Brushes]::White,200,450,120,70)
        $g.FillRectangle($strip,320,450,60,70)
        $g.FillRectangle([Drawing.Brushes]::White,500,250,[int]$sender.Tag,90)
    })
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $timer.Interval = 1500
    $timer.Add_Tick({
        if ($clock.Elapsed.TotalSeconds -ge $LifetimeSeconds) { $form.Close(); return }
        $form.Tag = 280 - [int]$form.Tag
        $form.Invalidate([Drawing.Rectangle]::new(500,250,180,90))
        $form.Update()
        $form.Text = "$Title - $($form.Tag)"
    })
    $timer.Start()
    [Windows.Forms.Application]::Run($form)
} finally {
    $timer.Dispose()
    $form.Dispose()
    $strip.Dispose()
    [void][RulerFixtureDpi]::SetThreadDpiAwarenessContext($previous)
}
