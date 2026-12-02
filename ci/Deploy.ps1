param([Parameter(Mandatory=$true)][string]$Image, [string]$Deployment='riot-server')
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
& "$PSScriptRoot/Smoke.ps1" -Context $context -Namespace $namespace -Image $Image
if(-not $?) { throw 'Smoke check failed' }
$logs=K logs -l app=riot-server --tail=5000 --prefix=true
$logs | Set-Content artifacts/server.log -Encoding UTF8
if(($logs -join "`n") -notmatch [regex]::Escape("Build version: $Image")) { throw 'New image version is absent from server log' }
K get events --sort-by=.metadata.creationTimestamp | Set-Content artifacts/events.txt -Encoding UTF8
