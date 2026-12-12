# Runs in Windows PowerShell 5.1, so a clean Windows 10 machine needs nothing installed.
param(
    [Parameter(Mandatory)][string]$Package,
    [ValidateRange(1,10)][int]$Samples=5,
    [ValidatePattern('^[a-z0-9-]+$')][string]$Tag='windows',
    [string]$Output='.',
    # Also press Start and the New match sheet's Start through UI Automation, for the deal endpoint.
    [switch]$Deal
)
$ErrorActionPreference='Stop'
if($Deal){Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes}
Add-Type -TypeDefinition @'
using System; using System.Collections.Concurrent; using System.Diagnostics;
public sealed class StartupCapture {
    public readonly ConcurrentQueue<string> Lines = new ConcurrentQueue<string>();
    public Process Child;
    public static StartupCapture Launch(string exe, string folder) {
        var capture = new StartupCapture();
        var info = new ProcessStartInfo(exe) { WorkingDirectory = folder, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        capture.Child = new Process { StartInfo = info };
        DataReceivedEventHandler receive = (s, e) => { if (e.Data != null) capture.Lines.Enqueue(DateTime.Now.Ticks + "|" + e.Data); };
        capture.Child.OutputDataReceived += receive; capture.Child.ErrorDataReceived += receive;
        capture.Child.Start(); capture.Child.BeginOutputReadLine(); capture.Child.BeginErrorReadLine();
        return capture;
    }
}
'@
$exe=(Resolve-Path -LiteralPath (Join-Path $Package 'PocketEngine.Client.Desktop.exe')).Path
$outputRoot=(Resolve-Path -LiteralPath $Output).Path
function Median([double[]]$Values){
    $sorted=@($Values|Sort-Object); $middle=[int][Math]::Floor($sorted.Count/2)
    if($sorted.Count%2){return $sorted[$middle]} return ($sorted[$middle-1]+$sorted[$middle])/2
}
# Milestones are timed by when their line arrives, against the OS process start time. The client's own clock starts at its Main
# and so leaves out the .NET runtime's start.
function Milestones($Capture,$Started){
    @(foreach($line in $Capture.Lines.ToArray()){
        $at,$text=$line -split '\|',2
        if($text -match '^PocketEngine\.Startup (\{.+\})$'){
            $event=$Matches[1]|ConvertFrom-Json
            if($event.Milestone){[pscustomobject]@{Milestone=$event.Milestone;Ms=([long]$at-$Started.Ticks)/10000.0;ClientMs=$event.ProcessMilliseconds}}
        }
    })
}
function WaitFor($Capture,$Started,[string]$Name){
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while($clock.Elapsed.TotalSeconds -lt 60){
        $found=@(Milestones $Capture $Started|Where-Object Milestone -eq $Name)
        if($found.Count){return $found[0]}
        if($Capture.Child.HasExited){throw "The client exited with $($Capture.Child.ExitCode) before $Name."}
        Start-Sleep -Milliseconds 50
    }
    throw "No $Name within 60 seconds."
}
function PressStart($Capture){
    $condition=New-Object Windows.Automation.AndCondition(
        (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty,[Windows.Automation.ControlType]::Button)),
        (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty,'Start')))
    $Capture.Child.Refresh()
    $window=[Windows.Automation.AutomationElement]::FromHandle($Capture.Child.MainWindowHandle)
    $buttons=@($window.FindAll([Windows.Automation.TreeScope]::Descendants,$condition)|Where-Object {$_.Current.IsEnabled -and -not $_.Current.IsOffscreen})
    if(-not $buttons.Count){throw 'No enabled Start button found.'}
    $buttons[-1].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}
$os=Get-CimInstance Win32_OperatingSystem; $machine=Get-CimInstance Win32_ComputerSystem
$environment=[ordered]@{OS=$os.Caption;Build=$os.BuildNumber;MemoryMiB=[Math]::Round($machine.TotalPhysicalMemory/1MB);FreeMemoryMiB=[Math]::Round($os.FreePhysicalMemory/1KB);
    LogicalProcessors=$machine.NumberOfLogicalProcessors;Processor=@(Get-CimInstance Win32_Processor)[0].Name;Model=$machine.Model;HypervisorPresent=$machine.HypervisorPresent;
    Display=@(Get-CimInstance Win32_VideoController|ForEach-Object {"$($_.Name), driver $($_.DriverVersion), $($_.CurrentHorizontalResolution)x$($_.CurrentVerticalResolution)"});
    Artwork=(Test-Path -LiteralPath (Join-Path $Package 'artwork\artwork.json'))}
$runs=New-Object Collections.Generic.List[object]; $failure=$null
try {
    for($sample=1;$sample -le $Samples;$sample++){
        $capture=[StartupCapture]::Launch($exe,(Split-Path $exe)); $started=$capture.Child.StartTime
        try {
            $screen=WaitFor $capture $started 'preview-layout-ready'
            $run=[ordered]@{Sample=$sample;StartScreenMs=$screen.Ms}
            if($Deal){
                Start-Sleep -Milliseconds 700; PressStart $capture
                [void](WaitFor $capture $started 'new-match-ready')
                Start-Sleep -Milliseconds 700; PressStart $capture
                $live=WaitFor $capture $started 'live-input-ready'
                $requested=@(Milestones $capture $started|Where-Object Milestone -eq 'start-requested')[-1]
                $run.DealMs=$live.Ms-$requested.Ms
            }
            Start-Sleep -Seconds 2; $capture.Child.Refresh()
            $run.PrivateMiB=[Math]::Round($capture.Child.PrivateMemorySize64/1MB,1)
            $run.Milestones=@(Milestones $capture $started)
            $runs.Add([pscustomobject]$run)
            Write-Output ("Sample {0}/{1}: start screen {2:N0} ms{3}; private {4} MiB" -f $sample,$Samples,$run.StartScreenMs,$(if($Deal){"; deal {0:N0} ms" -f $run.DealMs}),$run.PrivateMiB)
        } finally {
            if(-not $capture.Child.HasExited){[void]$capture.Child.CloseMainWindow(); if(-not $capture.Child.WaitForExit(5000)){$capture.Child.Kill()}}
        }
    }
} catch {$failure=$_.Exception.Message}
$result=[ordered]@{UTC=[DateTime]::UtcNow.ToString('o');Tag=$Tag;Complete=($null -eq $failure);Failure=$failure;Environment=$environment;
    ExeSHA256=(Get-FileHash $exe).Hash.ToLowerInvariant();ClientSHA256=(Get-FileHash (Join-Path $Package 'PocketEngine.Client.Avalonia.dll')).Hash.ToLowerInvariant();
    Conditions='New process each run; OS file caches kept, no reboot between runs';Samples=$runs.ToArray()}
if($runs.Count){
    $median=Median @($runs|ForEach-Object StartScreenMs)
    $result.StartScreen=[ordered]@{Endpoint='OS process start to preview-layout-ready';TargetMs=3000;MedianMs=$median;MeetsTimingTarget=(-not $failure -and $Samples -eq 5 -and $median -le 3000)}
    if($Deal){$dealMedian=Median @($runs|ForEach-Object DealMs); $result.Deal=[ordered]@{Endpoint='start-requested to live-input-ready';TargetMs=2000;MedianMs=$dealMedian;MeetsTimingTarget=(-not $failure -and $Samples -eq 5 -and $dealMedian -le 2000)}}
}
$path=Join-Path $outputRoot "windows-startup-$Tag.json"
[IO.File]::WriteAllText($path,($result|ConvertTo-Json -Depth 8)+"`n",(New-Object Text.UTF8Encoding($false)))
Write-Output "Recorded $path"
if($failure){throw $failure}
