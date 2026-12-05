function Invoke-ClientAdb {
    param([string]$AdbPath,[string]$Device,[string[]]$Arguments,[ValidateRange(1,180)][int]$TimeoutSeconds=60)
    $info=[Diagnostics.ProcessStartInfo]::new($AdbPath)
    $info.UseShellExecute=$false; $info.CreateNoWindow=$true
    $info.RedirectStandardOutput=$true; $info.RedirectStandardError=$true
    foreach($arg in @('-s',$Device)+$Arguments){$info.ArgumentList.Add($arg)}
    $command=[Diagnostics.Process]::Start($info)
    try {
        $stdout=$command.StandardOutput.ReadToEndAsync()
        $stderr=$command.StandardError.ReadToEndAsync()
        if(-not $command.WaitForExit($TimeoutSeconds*1000)){
            $command.Kill()
            throw "ADB timed out after $TimeoutSeconds seconds; command outcome is unverified. Reconnect and recheck the installed APK before retrying."
        }
        $output=$stdout.GetAwaiter().GetResult(); $errorText=$stderr.GetAwaiter().GetResult()
        if($command.ExitCode){throw ('ADB failed: '+($Arguments -join ' ')+"`n"+$errorText+$output)}
        if($output){return @($output.TrimEnd() -split '\r?\n')}
        return @()
    } finally { $command.Dispose() }
}
