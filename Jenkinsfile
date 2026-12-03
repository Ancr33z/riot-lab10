pipeline {
    agent any
    options {
        buildDiscarder(logRotator(numToKeepStr: '4'))
        skipDefaultCheckout(true)
        disableConcurrentBuilds()
        timeout(time: 15, unit: 'MINUTES')
    }
    environment {
        IMAGE = "riot-lab10-server:${BUILD_NUMBER}"
        DEPLOYMENT = 'riot-server-missing'
        KUBE_CONTEXT = 'docker-desktop'
        KUBE_NAMESPACE = 'lab10'
    }
    stages {
        stage('Checkout') {
            steps { deleteDir(); checkout scm }
        }
        stage('Restore') {
            steps { bat 'dotnet restore CarService.sln -p:NuGetAudit=false' }
        }
        stage('Build') {
            steps { bat 'dotnet build CarService.sln -c Release --no-restore' }
        }
        stage('Test') {
            steps {
                bat 'dotnet test docs/tests/Tests.csproj -c Release --no-build --filter "Category!=Integration&Category!=Load" --logger "trx;LogFileName=unit.trx" --results-directory artifacts/tests'
                bat 'dotnet test docs/tests/Tests.csproj -c Release --no-build --filter "Category=Integration" --logger "trx;LogFileName=integration.trx" --results-directory artifacts/tests'
                bat 'dotnet test docs/tests/Tests.csproj -c Release --no-build --filter "Category=Load" --logger "trx;LogFileName=load.trx" --results-directory artifacts/tests'
            }
        }
        stage('Package') {
            steps {
                bat 'docker build -t %IMAGE% -f Server/Dockerfile .'
                bat 'docker image inspect %IMAGE% > artifacts/image.json'
            }
        }
        stage('Deploy') {
            steps {
                powershell '''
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
New-Item -ItemType Directory artifacts -Force | Out-Null
K get nodes
if($Deployment -ne 'riot-server') { throw "Deployment '$Deployment' does not match deployment.yaml: expected riot-server" }
& kubectl --context $context create namespace $namespace --dry-run=client -o yaml | & kubectl --context $context apply -f -
if($LASTEXITCODE -ne 0) { throw 'Cannot create namespace' }
K apply -f configmap.yaml -f service.yaml
$yaml=(Get-Content deployment.yaml -Raw).Replace('riot-lab10-server:latest',$Image).Replace('value: local',"value: $Image")
$yaml | Set-Content artifacts/deployment.yaml -Encoding UTF8
K apply -f artifacts/deployment.yaml
K set image "deployment/$Deployment" "server=$Image"
K rollout status "deployment/$Deployment" --timeout=180s
K get 'deployments,pods,services' | Set-Content artifacts/kubernetes.txt -Encoding UTF8
K get deployment $Deployment -o json | Set-Content artifacts/deployment.json -Encoding UTF8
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
$logs=K logs -l app=riot-server --tail=5000 --prefix=true
$logs | Set-Content artifacts/server.log -Encoding UTF8
if(($logs -join "`n") -notmatch [regex]::Escape("Build version: $Image")) { throw 'New image version is absent from server log' }
K get events --sort-by=.metadata.creationTimestamp | Set-Content artifacts/events.txt -Encoding UTF8
'''
            }
        }
    }
    post {
        always { archiveArtifacts artifacts: 'artifacts/**/*', allowEmptyArchive: true }
    }
}
