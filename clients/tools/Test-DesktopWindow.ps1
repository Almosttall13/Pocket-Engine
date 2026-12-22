# Milestone 5 L4: the real desktop window on Windows opens portrait and inside the work area, has no maximize box, is held portrait while an
# edge is dragged (WM_SIZING, which only the native window gets) and puts a landscape size right (a snap). Build the Desktop project first.
param([string]$Executable,[string]$Output)
$ErrorActionPreference='Stop'
$clientRoot=Split-Path $PSScriptRoot
if(-not $Executable){$Executable=Join-Path $clientRoot 'PocketEngine.Client.Desktop/bin/Release/net10.0/PocketEngine.Client.Desktop.exe'}
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class DesktopWindowProbe
{
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; public int Width { get { return Right - Left; } } public int Height { get { return Bottom - Top; } } }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hwnd, uint message, IntPtr wParam, ref Rect rect);
    [DllImport("user32.dll")] public static extern bool SystemParametersInfo(uint action, uint parameter, out Rect rect, uint update);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
}
'@
[void][DesktopWindowProbe]::SetProcessDPIAware()
$results=[ordered]@{}
function Client($handle){$r=New-Object DesktopWindowProbe+Rect;[void][DesktopWindowProbe]::GetClientRect($handle,[ref]$r);$r}
function Outline($handle){$r=New-Object DesktopWindowProbe+Rect;[void][DesktopWindowProbe]::GetWindowRect($handle,[ref]$r);$r}
function Check($name,[bool]$condition,$seen){$results[$name]="$seen";if(-not $condition){throw "${name}: $seen"};Write-Host "ok - $name ($seen)"}
$process=Start-Process -FilePath $Executable -PassThru
try{
  $deadline=(Get-Date).AddSeconds(60)
  do{Start-Sleep -Milliseconds 250;$process.Refresh();if($process.HasExited){throw "The client exited with $($process.ExitCode)."}}while($process.MainWindowHandle -eq [IntPtr]::Zero -and (Get-Date) -lt $deadline)
  $handle=$process.MainWindowHandle
  if($handle -eq [IntPtr]::Zero){throw 'The client showed no window in 60 s.'}
  Start-Sleep -Seconds 3
  $work=New-Object DesktopWindowProbe+Rect;[void][DesktopWindowProbe]::SystemParametersInfo(0x30,0,[ref]$work,0)
  $client=Client $handle;$outline=Outline $handle
  Check 'opens portrait' ([Math]::Abs($client.Width/$client.Height-0.5625) -lt 0.01) "$($client.Width) x $($client.Height)"
  Check 'opens inside the work area' ($outline.Top -ge $work.Top -and $outline.Bottom -le $work.Bottom) "$($outline.Top) to $($outline.Bottom) in $($work.Top) to $($work.Bottom)"
  Check 'has no maximize box' (([DesktopWindowProbe]::GetWindowLong($handle,-16) -band 0x10000) -eq 0) 'WS_MAXIMIZEBOX is off'
  $frameWidth=$outline.Width-$client.Width;$frameHeight=$outline.Height-$client.Height
  # Edge 2 is the right one, 1 the left; the side that is not dragged must not move.
  foreach($edge in 2,1){
    $asked=Outline $handle;if($edge -eq 2){$asked.Right+=3000}else{$asked.Left-=3000}
    [void][DesktopWindowProbe]::SendMessage($handle,0x0214,[IntPtr]$edge,[ref]$asked)
    $aspect=($asked.Width-$frameWidth)/($asked.Height-$frameHeight)
    $still=if($edge -eq 2){$asked.Left -eq $outline.Left}else{$asked.Right -eq $outline.Right}
    Check "dragging edge $edge stops at 3:4" ($still -and [Math]::Abs($aspect-0.75) -lt 0.01) ('{0:0.000}' -f $aspect)
  }
  [void][DesktopWindowProbe]::SetWindowPos($handle,[IntPtr]::Zero,20,20,960,700,0x14)
  Start-Sleep -Seconds 2
  $client=Client $handle
  Check 'a landscape size is put right' ([Math]::Abs($client.Width/$client.Height-0.75) -lt 0.01) "$($client.Width) x $($client.Height)"
  $process.Refresh();Check 'still runs' (-not $process.HasExited) 'the client is up'
}
finally{if(-not $process.HasExited){$process.Kill()}}
if($Output){$results|ConvertTo-Json|Set-Content -Path $Output}
