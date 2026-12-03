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
$env:JENKINS_HOME='C:\unik\RiOT\.lab10-ci\home'
& 'C:\unik\RiOT\.lab10-ci\java\jdk-21.0.13.1+2-jre\bin\java.exe' -jar 'C:\unik\RiOT\.lab10-ci\jenkins.war' --httpListenAddress=127.0.0.1 --httpPort=8081
```

Дождаться Ready у Node. Jenkins: http://127.0.0.1:8081/job/riot-lab10/.
Пользователь: lab10. Данные входа хранятся вне репозитория в локальной папке .lab10-ci.
Jenkins и Git daemon слушают только 127.0.0.1. Если Jenkins уже открыт, повторно запускать его не нужно.
Окно с командой Java оставить открытым. Git daemon при необходимости запустить в другом PowerShell:

```powershell
git daemon --reuseaddr --export-all --base-path=C:/unik/RiOT/.lab10-ci/repos --listen=127.0.0.1 --port=9418
```

Это окно также оставить открытым.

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
4. Test — запускает новый набор: 11 unit-проверок, две интеграционные и одну нагрузочную.
5. Package — собирает riot-lab10-server:НОМЕР_СБОРКИ и сохраняет сведения об образе.
6. Deploy — применяет YAML в lab10, обновляет образ, ждёт rollout и проверяет операции через Service.

Ошибка обязательной команды останавливает последующие этапы. post/always сохраняет доступные
отчёты даже при ошибке. Каждый запуск получает чистый workspace.

Образ доступен Kubernetes через общий Docker Engine Docker Desktop. В этой среде registry
не требуется. Для удалённого кластера нужен доступный registry, для Minikube — загрузка образа.
Контекст закреплён как docker-desktop, namespace — lab10. Ресурсы lab9 не изменяются.

## Что добавлено

- Jenkinsfile — все этапы, развертывание, четыре операции через Service и сбор журналов.
  Временный порт проверки 5012 закрывается автоматически. Отдельных .ps1 в проекте нет.
- docs/tests/NetworkTests.cs — TCP-интеграция и нагрузка 20 клиентов / 220 запросов.
- docs/tests/UnitTests.cs — проверки большинства голосов и создания событий.
- docs/jenkins-job.xml — конфигурация Pipeline from SCM без секретов.
- docs/tables.md, docs/experiments.md, docs/defense.md — результаты и объяснение для защиты.

В Server/Program.cs добавлены вывод APP_VERSION и информационная строка ЛР10.
Deployment передаёт версию образа, ConfigMap — APP_MODE=cicd.
Dockerfile сохранён из ЛР9/ЛР8.

## Тестирование

```powershell
dotnet test CarService.sln -c Release -p:NuGetAudit=false
```

Два интеграционных теста проверяют по TCP жизненный цикл заказа, запрет ремонта до назначения
механика, занятость механика, обработку неверного JSON и неизвестной операции.
Нагрузочный тест запускает 20 задач-клиентов, каждая отправляет 10 запросов: создание заказа
и 9 чтений. Затем 20 клиентов одновременно назначают одного механика на пересекающиеся интервалы:
успех должен получить один, остальные 19 — ожидаемый отказ «Механик занят».
Итого 220 запросов и дополнительное контрольное чтение всех 20 заказов.
В TRX записываются длительность и запросы в секунду.
Это учебная нагрузка, не измерение предельной производительности.

После Deploy запросы проходят через Service к настоящему серверу в Linux-контейнере Kubernetes.
Smoke создаёт заказ, назначает механика, начинает и завершает ремонт, проверяет Completed.
Штатные репликация, Pub/Sub и голосование сохранены.
У каждого Pod своя SQLite в emptyDir. Новое развертывание может удалить прежние заказы.

## Повторение экспериментов

Ошибка тестирования: в UnitTests.cs временно заменить InlineData(5, 3) на InlineData(5, 4),
commit/push и Build Now. Ожидается Failure на Test, Package и Deploy пропущены.
Вернуть правильное ожидаемое значение.

Ошибка Deploy: при исправных тестах в Jenkinsfile временно указать
DEPLOYMENT = 'riot-server-missing', commit/push и Build Now. Образ будет собран,
Deploy завершится ошибкой несовпадения имени с deployment.yaml до изменения ресурсов.
Вернуть riot-server и повторить Pipeline.

Новая версия: изменить информационную строку в Server/Program.cs, commit/push и Build Now.
В журнале нового Pod должны быть изменённая строка и новый Build version.
Подтверждения проведённых экспериментов находятся в docs/runs.

## Настройка Jenkins на другом компьютере

Нужны Java 21+, Jenkins LTS, .NET SDK, Git, Docker Desktop с Kubernetes и kubectl.
Jenkins запускать от учётной записи, которой доступны Docker и kubeconfig нужного кластера.
Плагины: Pipeline, Git, Pipeline: Stage View; зависимости устанавливаются вместе с ними.

Создать Pipeline job riot-lab10 → Definition: Pipeline script from SCM → SCM: Git →
Repository URL: адрес своего репозитория → Branch: */main → Script Path: Jenkinsfile.
Образец настройки — docs/jenkins-job.xml. Для службы отдельно настроить PATH, Docker и kubeconfig.
Секреты хранить в Jenkins Credentials. На этом компьютере инструменты находятся в C:\unik\RiOT\.lab10-ci.
Команды запуска выполнять в обычном PowerShell пользователя.

Документация: https://www.jenkins.io/doc/book/pipeline/jenkinsfile/,
https://www.jenkins.io/doc/book/installing/war-file/.
