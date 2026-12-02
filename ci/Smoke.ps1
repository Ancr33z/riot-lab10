param([string]$Context='docker-desktop', [string]$Namespace='lab10', [string]$Image)
$ErrorActionPreference='Stop'
function Request($operation,$data=@{}) {
    $client=[Net.Sockets.TcpClient]::new()
    try {
        $client.Connect('127.0.0.1',5012)
        $stream=$client.GetStream(); $stream.ReadTimeout=10000
        $writer=[IO.StreamWriter]::new($stream,[Text.UTF8Encoding]::new($false)); $writer.AutoFlush=$true
        $reader=[IO.StreamReader]::new($stream)
        $writer.WriteLine((@{operation=$operation;data=$data}|ConvertTo-Json -Compress))
        $response=$reader.ReadLine()|ConvertFrom-Json
        if(-not $response.success) { throw ($response|ConvertTo-Json -Depth 10) }
        return $response
    } finally { $client.Dispose() }
}
$info=[Diagnostics.ProcessStartInfo]::new('kubectl')
$info.Arguments="--context $Context -n $Namespace port-forward service/riot-server 5012:5009"
$info.UseShellExecute=$false; $info.CreateNoWindow=$true
$info.RedirectStandardOutput=$true; $info.RedirectStandardError=$true
$forward=[Diagnostics.Process]::Start($info)
$out=$forward.StandardOutput.ReadToEndAsync(); $err=$forward.StandardError.ReadToEndAsync()
try {
    $ready=$false
    for($i=0;$i -lt 40;$i++) {
        try { $null=Request 'GetState'; $ready=$true; break } catch { Start-Sleep -Milliseconds 250 }
    }
    if(-not $ready) { throw 'Service port-forward is not ready' }
    $order=(Request 'CreateRepairOrder' @{customerId=1;carId=1;serviceId=1;description="CI $Image"}).data.id
    $null=Request 'AssignMechanic' @{repairOrderId=$order;mechanicId=1;assignedFrom=[DateTimeOffset]::UtcNow.AddMinutes(-1).ToString('O');assignedUntil=[DateTimeOffset]::UtcNow.AddHours(1).ToString('O')}
    $null=Request 'UpdateRepairStatus' @{repairOrderId=$order;status='InProgress'}
    $null=Request 'CloseRepair' @{repairOrderId=$order}
    $state=Request 'GetState'
    if(-not ($state.data|Where-Object { $_.id -eq $order -and $_.status -eq 'Completed' })) { throw 'Order was not completed' }
    @{Image=$Image;OrderId=$order;Status='Completed';Operations=4;Access='Service via port-forward'} | ConvertTo-Json | Set-Content artifacts/smoke.json -Encoding UTF8
    Write-Output "Service check passed: Order=$order Status=Completed Image=$Image"
} finally {
    if(-not $forward.HasExited) { $forward.Kill(); $forward.WaitForExit() }
    $out.Result | Set-Content artifacts/port-forward.log -Encoding UTF8
    $err.Result | Set-Content artifacts/port-forward-error.log -Encoding UTF8
    $forward.Dispose()
}
