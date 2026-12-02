param([string]$ToolsRoot='C:\unik\RiOT\.lab10-ci')
$ErrorActionPreference='Stop'
if(-not (Get-NetTCPConnection -State Listen -LocalPort 9418 -ErrorAction SilentlyContinue)) {
    Start-Process git -ArgumentList 'daemon','--reuseaddr','--export-all',"--base-path=$ToolsRoot/repos",'--listen=127.0.0.1','--port=9418' -WindowStyle Hidden
}
if(-not (Get-NetTCPConnection -State Listen -LocalPort 8081 -ErrorAction SilentlyContinue)) {
    $env:JENKINS_HOME=Join-Path $ToolsRoot 'home'
    $java=(Get-ChildItem "$ToolsRoot/java" -Filter java.exe -Recurse | Select-Object -First 1).FullName
    Start-Process $java -ArgumentList '-Dfile.encoding=UTF-8','-jar',"$ToolsRoot/jenkins.war",'--httpListenAddress=127.0.0.1','--httpPort=8081' -WindowStyle Hidden -RedirectStandardOutput "$ToolsRoot/jenkins-out.log" -RedirectStandardError "$ToolsRoot/jenkins-error.log"
}
Write-Output 'Jenkins: http://127.0.0.1:8081/job/riot-lab10/'
