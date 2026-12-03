// ЛР10: Pipeline по примеру, адаптированный для автосервиса и Docker Desktop.
pipeline {
    agent { node { label 'windows-lab10' } }
    options {
        buildDiscarder(logRotator(numToKeepStr: '4'))
        skipDefaultCheckout(true)
        disableConcurrentBuilds()
        timeout(time: 30, unit: 'MINUTES')
    }
    environment {
        KUBE_CONTEXT = 'docker-desktop'
        KUBE_NAMESPACE = 'lab10'
        DEPLOYMENT = 'riot-server-missing'
        CONTAINER = 'server'
        RESULTS_DIR = "results/${BUILD_NUMBER}"
    }
    stages {
        stage('Checkout') {
            steps {
                deleteDir()
                script {
                    def revision = checkout scm
                    env.GIT_COMMIT = revision.GIT_COMMIT
                    env.IMAGE = "riot-lab10-server:lab10-${env.BUILD_NUMBER}-${env.GIT_COMMIT.take(8)}"
                }
                bat encoding: 'UTF-8', script: '@chcp 65001 >nul\r\ndotnet --version && git --version && docker --version && kubectl version --client'
            }
        }
        stage('Restore') {
            steps { bat encoding: 'UTF-8', script: '@chcp 65001 >nul\r\ndotnet restore CarService.sln -p:NuGetAudit=false' }
        }
        stage('Build') {
            steps { bat encoding: 'UTF-8', script: '@chcp 65001 >nul\r\ndotnet build CarService.sln -c Release --no-restore' }
        }
        stage('Test') {
            steps {
                bat encoding: 'UTF-8', script: '@chcp 65001 >nul\r\ndotnet test docs/tests/Tests.csproj -c Release --no-build --filter "Category!=Integration&Category!=Load" --logger "trx;LogFileName=unit.trx" --results-directory %RESULTS_DIR%/tests'
                bat encoding: 'UTF-8', script: '@chcp 65001 >nul\r\ndotnet test docs/tests/Tests.csproj -c Release --no-build --filter "Category=Integration" --logger "trx;LogFileName=integration.trx" --results-directory %RESULTS_DIR%/tests'
                bat encoding: 'UTF-8', script: '@chcp 65001 >nul\r\ndotnet test docs/tests/Tests.csproj -c Release --no-build --filter "Category=Load" --logger "trx;LogFileName=load.trx" --results-directory %RESULTS_DIR%/tests'
            }
        }
        stage('Package') {
            steps {
                bat encoding: 'UTF-8', script: '@chcp 65001 >nul\r\ndocker info && docker build -f Server/Dockerfile -t %IMAGE% .'
                bat encoding: 'UTF-8', script: '@chcp 65001 >nul\r\ndocker image inspect %IMAGE% > %RESULTS_DIR%/image.json'
            }
        }
        stage('Deploy') {
            steps { bat encoding: 'UTF-8', script: '@chcp 65001 >nul\r\npowershell -NoProfile -ExecutionPolicy Bypass -File scripts/Deploy.ps1' }
        }
    }
    post {
        always { archiveArtifacts artifacts: "results/${env.BUILD_NUMBER}/**", allowEmptyArchive: true }
        success { echo 'Pipeline завершён: приложение проверено через Service.' }
        failure { echo 'Pipeline остановлен. Причина в Console Output.' }
    }
}
