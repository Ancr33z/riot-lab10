pipeline {
    agent any
    options {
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
            steps { powershell '. ./ci/Deploy.ps1 -Image $env:IMAGE -Deployment $env:DEPLOYMENT' }
        }
    }
    post {
        always { archiveArtifacts artifacts: 'artifacts/**/*', allowEmptyArchive: true }
    }
}
