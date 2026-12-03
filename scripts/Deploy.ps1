# Развертывание и TCP-проверка автосервиса через Service.
$Image=$env:IMAGE
$Deployment=$env:DEPLOYMENT
$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
$context=$env:KUBE_CONTEXT
if(-not $context) { $context='docker-desktop' }
$namespace=$env:KUBE_NAMESPACE
if(-not $namespace) { $namespace='lab10' }
function K {
    $result=& kubectl --context $context -n $namespace @args
    if($LASTEXITCODE -ne 0) { throw "kubectl failed: $args" }
    return $result
}
$results="results/$env:BUILD_NUMBER"
New-Item -ItemType Directory $results -Force | Out-Null
Start-Transcript -Path "$results/deploy.log" -Force
try {
K get nodes
$before=K get deployment $Deployment -o json | ConvertFrom-Json
if($env:CONTAINER -notin $before.spec.template.spec.containers.name) { throw 'Container not found in Deployment' }
& kubectl --context $context create namespace $namespace --dry-run=client -o yaml | & kubectl --context $context apply -f -
if($LASTEXITCODE -ne 0) { throw 'Cannot create namespace' }
K apply -f configmap.yaml -f service.yaml
$yaml=(Get-Content deployment.yaml -Raw).Replace('riot-lab10-server:latest',$Image).Replace('value: local',"value: $Image")
$yaml | Set-Content "$results/deployment.yaml" -Encoding UTF8
K apply -f "$results/deployment.yaml"
K set image "deployment/$Deployment" "$($env:CONTAINER)=$Image"
K rollout status "deployment/$Deployment" --timeout=180s
K get 'deployments,pods,services' | Set-Content "$results/kubernetes.txt" -Encoding UTF8
K get deployment $Deployment -o json | Set-Content "$results/deployment.json" -Encoding UTF8
$ErrorActionPreference='Stop'
function Request($operation,$data=@{}) {
    $client=[Net.Sockets.TcpClient]::new()
    try {
        $client.Connect('127.0.0.1',$port)
        $stream=$client.GetStream(); $stream.ReadTimeout=10000
        $writer=[IO.StreamWriter]::new($stream,[Text.UTF8Encoding]::new($false)); $writer.AutoFlush=$true
        $reader=[IO.StreamReader]::new($stream)
        $writer.WriteLine((@{operation=$operation;data=$data}|ConvertTo-Json -Compress))
        $response=$reader.ReadLine()|ConvertFrom-Json
        if(-not $response.success) { throw ($response|ConvertTo-Json -Depth 10) }
        return $response
    } finally { $client.Dispose() }
}
$listener=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
$listener.Start(); $port=$listener.LocalEndpoint.Port; $listener.Stop()
$info=[Diagnostics.ProcessStartInfo]::new('kubectl')
$info.Arguments="--context $Context -n $Namespace port-forward service/riot-server ${port}:5009 --address 127.0.0.1"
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
    @{Image=$Image;OrderId=$order;Status='Completed';Operations=4;Access='Service via port-forward'} | ConvertTo-Json | Set-Content "$results/smoke.json" -Encoding UTF8
    Write-Output "Service check passed: Order=$order Status=Completed Image=$Image"
} finally {
    if(-not $forward.HasExited) { $forward.Kill(); $forward.WaitForExit() }
    $out.Result | Set-Content "$results/port-forward.log" -Encoding UTF8
    $err.Result | Set-Content "$results/port-forward-error.log" -Encoding UTF8
    $forward.Dispose()
}
$logs=K logs -l app=riot-server --tail=5000 --prefix=true
$logs | Set-Content "$results/server.log" -Encoding UTF8
if(($logs -join "`n") -notmatch [regex]::Escape("Build version: $Image")) { throw 'New image version is absent from server log' }
K get events --sort-by=.metadata.creationTimestamp | Set-Content "$results/events.txt" -Encoding UTF8
$source=Get-Content Server/Program.cs -Raw -Encoding UTF8
$expected=[regex]::Match($source,'Log\("Release: ([^"]+)"\)').Groups[1].Value
if(-not $expected -or ($logs -join "`n") -notmatch [regex]::Escape("Release: $expected")) { throw 'Source release does not match server log' }
Write-Output "Image=$Image; Release=$expected; Commit=$env:GIT_COMMIT"
} finally { Stop-Transcript }
