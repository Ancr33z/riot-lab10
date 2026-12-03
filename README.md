# ЛР10 — CI/CD, вариант 5 «Автосервис»

Продолжение ЛР9 в отдельной папке. Бизнес-логика и клиент сохранены.
Добавлены Pipeline, сетевые тесты, проверка развертывания и вывод версии сборки в журнал.

[Таблицы](docs/tables.md) · [Результаты экспериментов](docs/experiments.md) ·
[Объяснение для защиты](docs/defense.md) · [Архитектура](docs/architecture.png).

## Запуск на этом компьютере

В обычном PowerShell:

```powershell
cd C:\unik\RiOT\решение\lab10
docker desktop start
kubectl --context docker-desktop get nodes
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Start-Jenkins.ps1
```

Дождаться Ready у Node. Jenkins: http://127.0.0.1:8081/job/riot-lab10/.
Пользователь: lab10. Данные входа хранятся вне репозитория в локальной папке .lab10-ci.
Jenkins и Git daemon слушают только 127.0.0.1. Скрипт запускает их в фоне, если они ещё не работают.
Он копирует Initialize-Jenkins.groovy в init.groovy.d. При старте Groovy настраивает метку
исполнителя windows-lab10 и задание riot-lab10. Существующие пользователи и данные входа сохраняются.

В задании riot-lab10 нажать **Build Now**. В номере сборки открыть **Console Output**,
этапы смотреть в **Stage View**, отчёты и журналы — в **Artifacts** выбранной сборки.

Для клиента в отдельном PowerShell:

```powershell
cd C:\unik\RiOT\решение\lab10
kubectl --context docker-desktop -n lab10 port-forward service/riot-server 5011:5009
```

Это окно оставить открытым. В другом PowerShell:

```powershell
cd C:\unik\RiOT\решение\lab10
dotnet run --project Client -- 5011
```

Пункт 8: клиент/автомобиль/услуга/механик 1, описание любое, даты Enter,
транзакция 1, вызвать ошибку 0. Далее пункты 3, 4 и 5 с полученным ID заказа.
После нового развертывания выбранный Pod заменяется: port-forward нужно запустить снова.

## Git и Jenkins

Рабочий репозиторий — эта папка, ветка main.
Локальный удалённый репозиторий: C:\unik\RiOT\.lab10-ci\repos\lab10.git.
Git daemon предоставляет его Jenkins по git://127.0.0.1:9418/lab10.git.
Push из рабочей папки идёт непосредственно в локальный bare-репозиторий.

```powershell
git add .
git commit -m "Describe the change"
git push
```

Затем нажать Build Now. Ручной запуск Pipeline разрешён условием.
Jenkins получает код через Git. Незакоммиченные изменения не попадут в сборку.
GitHub и публичная публикация не используются.

## Шесть этапов Jenkinsfile

1. Checkout — очищает workspace этого задания и получает исходники через checkout scm.
2. Restore — восстанавливает зависимости .NET.
3. Build — собирает решение в Release.
4. Test — отдельно запускает 51 прежнюю unit/регрессионную проверку, интеграционную и нагрузочную.
5. Package — собирает riot-lab10-server:lab10-НОМЕР-СОКРАЩЁННЫЙ_COMMIT и сохраняет сведения об образе.
6. Deploy — запускает scripts/Deploy.ps1: применяет YAML в lab10, обновляет образ, ждёт rollout и проверяет операции через Service.

Ошибка обязательной команды останавливает последующие этапы. post/always сохраняет доступные
отчёты даже при ошибке. Каждый запуск получает чистый workspace.

Jenkins хранит только четыре последние сборки: `buildDiscarder(logRotator(numToKeepStr: '4'))`.
Старые записи удаляются автоматически. Нумерация продолжает расти, чтобы теги образов не повторялись.

Образ доступен Kubernetes через общий Docker Engine Docker Desktop. В этой среде registry
не требуется. Для удалённого кластера нужен доступный registry, для Minikube — загрузка образа.
Контекст закреплён как docker-desktop, namespace — lab10. Ресурсы lab9 не изменяются.

## Что добавлено

- Jenkinsfile — короткое описание шести этапов по предоставленному примеру; команды bat выводятся в UTF-8.
- scripts/Deploy.ps1 — развертывание, четыре TCP-операции через Service и проверка версии по исходнику и журналу.
- scripts/Start-Jenkins.ps1 — запуск установленного Jenkins и локального Git daemon.
- scripts/Initialize-Jenkins.groovy — настройка исполнителя и Pipeline from SCM при старте Jenkins.
- docs/tests/NetworkTests.cs — TCP-интеграция и нагрузка 20 клиентов / 200 запросов.
- docs/jenkins-job.xml — конфигурация Pipeline from SCM без секретов.
- docs/tables.md, docs/experiments.md, docs/defense.md — результаты и объяснение для защиты.

В Server/Program.cs добавлены вывод APP_VERSION и информационная строка ЛР10.
Deployment передаёт версию образа, ConfigMap — APP_MODE=cicd.
Dockerfile сохранён из ЛР9/ЛР8.

Структура адаптирована из предоставленного примера: у нас CarService.sln, xUnit Category,
Docker Desktop и TCP-порт 5009. HTTP, Minikube и компоненты системы доставки из примера не добавлены.
Отчёты каждого запуска: results/НОМЕР/tests/*.trx, deploy.log, image.json, deployment.json,
smoke.json, server.log и events.txt. Jenkins сохраняет их в Artifacts. Папка results не входит в Git.
Временный локальный порт проверки выбирается автоматически и закрывается в finally.
Job запускается вручную: после Build Now все этапы автоматические. Poll SCM не включён.

## Тестирование

```powershell
dotnet test CarService.sln -c Release -p:NuGetAudit=false
```

Интеграционный тест соединяется по TCP и проверяет жизненный цикл заказа, в том числе отказ
начать ремонт до назначения механика. Нагрузочный тест запускает 20 задач-клиентов,
каждая отправляет 10 запросов: создание заказа и 9 чтений. Проверяются ответы, уникальные ID
и наличие всех 20 заказов. В TRX записываются длительность и запросы в секунду.
Это учебная нагрузка, не измерение предельной производительности.

После Deploy запросы проходят через Service к настоящему серверу в Linux-контейнере Kubernetes.
Smoke создаёт заказ, назначает механика, начинает и завершает ремонт, проверяет Completed.
Штатные репликация, Pub/Sub и голосование сохранены.
У каждого Pod своя SQLite в emptyDir. Новое развертывание может удалить прежние заказы.

## Повторение экспериментов

Ошибка тестирования: в ConsensusTests.cs временно заменить InlineData(5,3) на InlineData(5,4),
commit/push и Build Now. Ожидается Failure на Test, Package и Deploy пропущены.
Вернуть правильное ожидаемое значение.

Ошибка Deploy: при исправных тестах в Jenkinsfile временно указать
DEPLOYMENT = 'riot-server-missing', commit/push и Build Now. Образ будет собран,
Deploy завершится ошибкой NotFound при проверке Deployment до изменения ресурсов.
Вернуть riot-server и повторить Pipeline.

Новая версия: изменить информационную строку в Server/Program.cs, commit/push и Build Now.
В журнале нового Pod должны быть изменённая строка и новый Build version.
Подтверждения проведённых экспериментов находятся в docs/runs.

## Настройка Jenkins на другом компьютере

Нужны Java 21+, Jenkins LTS, .NET SDK, Git, Docker Desktop с Kubernetes и kubectl.
Jenkins запускать от учётной записи, которой доступны Docker и kubeconfig нужного кластера.
Плагины: Pipeline, Git, Pipeline: Stage View; зависимости устанавливаются вместе с ними.

Deploy, как в примере, проверяет существующий Deployment. Если ресурсов lab10 ещё нет,
один раз подготовить их из папки проекта:

```powershell
docker build -t riot-lab10-server:latest -f Server/Dockerfile .
kubectl --context docker-desktop create namespace lab10
kubectl --context docker-desktop -n lab10 apply -f configmap.yaml -f deployment.yaml -f service.yaml
kubectl --context docker-desktop -n lab10 rollout status deployment/riot-server
```

Для уже подготовленного namespace эти команды повторять не нужно. Затем Jenkins обновляет
образ автоматически. Перед первым Pipeline исполнителю нужна метка windows-lab10;
её устанавливает Initialize-Jenkins.groovy при запуске через Start-Jenkins.ps1.

Создать Pipeline job riot-lab10 → Definition: Pipeline script from SCM → SCM: Git →
Repository URL: адрес своего репозитория → Branch: */main → Script Path: Jenkinsfile.
Образец настройки — scripts/Initialize-Jenkins.groovy. Для службы отдельно настроить PATH, Docker и kubeconfig.
Секреты хранить в Jenkins Credentials. На этом компьютере инструменты находятся в C:\unik\RiOT\.lab10-ci.
Команды запуска выполнять в обычном PowerShell пользователя.

Документация: https://www.jenkins.io/doc/book/pipeline/jenkinsfile/,
https://www.jenkins.io/doc/book/installing/war-file/.
