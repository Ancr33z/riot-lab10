# Запускаем установленный локальный Jenkins от текущего пользователя.
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$tools=Join-Path (Split-Path (Split-Path $root -Parent) -Parent) '.lab10-ci'
$java=Get-ChildItem "$tools/java" -Filter java.exe -Recurse | Select-Object -First 1
if(-not $java) { throw 'В .lab10-ci/java не найдена Java 21.' }
if(-not (Get-NetTCPConnection -State Listen -LocalPort 9418 -ErrorAction SilentlyContinue)) {
    Start-Process git -ArgumentList 'daemon','--reuseaddr','--export-all',"--base-path=$tools/repos",'--listen=127.0.0.1','--port=9418' -WindowStyle Hidden
}
if(Get-NetTCPConnection -State Listen -LocalPort 8081 -ErrorAction SilentlyContinue) {
    Write-Output 'Jenkins уже доступен: http://127.0.0.1:8081/job/riot-lab10/'
    return
}
$env:JENKINS_HOME=Join-Path $tools 'home'
$env:LAB10_GIT_URL='git://127.0.0.1:9418/lab10.git'
# Временная настройка Git из IDE не должна попадать в процесс Jenkins.
$env:GIT_CONFIG_COUNT=$null
$init=Join-Path $env:JENKINS_HOME 'init.groovy.d'
New-Item -ItemType Directory -Path $init -Force | Out-Null
Copy-Item -LiteralPath "$PSScriptRoot/Initialize-Jenkins.groovy" -Destination "$init/lab10.groovy" -Force
$arguments=@('-Dfile.encoding=UTF-8','-jar',"$tools/jenkins.war",'--httpListenAddress=127.0.0.1','--httpPort=8081')
Start-Process $java.FullName -ArgumentList $arguments -WindowStyle Hidden -RedirectStandardOutput "$tools/jenkins-out.log" -RedirectStandardError "$tools/jenkins-error.log"
Write-Output 'Jenkins запускается: http://127.0.0.1:8081/job/riot-lab10/'
