# Защита ЛР10 — вариант 5 «Автосервис»

## Архитектура

Git → Jenkins → Restore → Build → Test → Docker image → Kubernetes.
Пользователь: Client → localhost:5011 → port-forward → Service → Pod Server → SQLite.
Схема: [architecture.png](architecture.png).

CI/CD автоматизирует доставку прежнего приложения. Внутри Server сохранены RequestHandler,
BusinessLogic, Primary/Replica SQLite, Pub/Sub и пять логических узлов голосования.
Логические узлы приложения не являются Node Kubernetes или агентами Jenkins.
У каждого Pod своё временное хранилище emptyDir. Pipeline не организует общую БД между Pod.

## Что показывать на защите

1. Исходная архитектура — схема и Client/Server; бизнес-операции прежние.
2. Репозиторий — Client, Server, docs/tests, Jenkinsfile, scripts и YAML. Результаты — docs/runs.
3. Git хранит версии кода и Pipeline; Jenkins строит конкретный commit.
4. В настройках Job: Pipeline script from SCM, Git URL https://github.com/Ancr33z/riot-lab10.git, ветка */main, Jenkinsfile в корне.
5. Jenkins выполняет команды, учитывает код завершения и сохраняет историю запусков.
6. Job — riot-lab10 на http://127.0.0.1:8081/job/riot-lab10/.
7. Jenkinsfile открыть в редакторе: это описание процесса, хранящееся в Git.
8. Pipeline последовательно проводит изменение от исходника до проверенного сервера.
9. Шесть этапов: Checkout → Restore → Build → Test → Package → Deploy.
10. В Console Output найти checkout scm, адрес репозитория и строку Checking out Revision.
11. Restore: dotnet restore CarService.sln. Восстанавливает NuGet-зависимости.
12. Build: dotnet build -c Release --no-restore. Собирает приложение и тесты.
13. Test: три команды dotnet test с фильтрами Category. Проверки: 51 прежняя, одна интеграционная, одна нагрузочная.
14. Успех тестов виден в Console Output и TRX из Artifacts.
15. Ошибочный тест: сборка #19, ожидание большинства для пяти узлов заменено с 3 на 4.
16. Assert.Equal не прошёл, dotnet test вернул ненулевой код; Package и Deploy помечены skipped.
17. Dockerfile: SDK собирает Server, runtime запускает Server.dll; схема БД копируется в образ.
18. Package: docker build выполняется только после Test.
19. Тег образа содержит BUILD_NUMBER и первые восемь символов Git commit. Это связывает сборку Jenkins и версию в Kubernetes.
20. Jenkins и Kubernetes Docker Desktop используют общий локальный image store. Push в registry не выполняется.
21. Deploy вызывает scripts/Deploy.ps1 и явно выбирает docker-desktop / lab10.
22. В deployment.json из Artifacts посмотреть spec.template.spec.containers[0].image.
23. В Console Output найти deployment successfully rolled out: обновление завершилось и есть готовые экземпляры.
24. kubectl -n lab10 get pods показывает Running и READY 1/1.
25. Клиентом выполнить создание, назначение, начало и завершение ремонта. Автоматический контроль делает те же четыре операции.
26. В новой версии в журнале присутствуют Release: lab10-v2 и Build version с новым тегом.
27. Сравнение ручного и автоматического развертывания находится в tables.md.
28. Преимущества: повторяемость, история, тесты до доставки, уникальный тег. Ограничения: Jenkins и Kubernetes на одном компьютере, ручной запуск Job, временная БД Pod, нет автоматического отката при неуспешном smoke.

## Команды для демонстрации

В PowerShell:

```powershell
kubectl --context docker-desktop -n lab10 get deployments,pods,services
kubectl --context docker-desktop -n lab10 describe deployment riot-server
kubectl --context docker-desktop -n lab10 logs deployment/riot-server --tail=-1
kubectl --context docker-desktop -n lab10 get events --sort-by=.metadata.creationTimestamp
docker image ls riot-lab10-server
```

Console Output — журнал Pipeline; kubectl logs — журнал приложения; get events — события Kubernetes.
Это разные источники. Ошибка настройки Pipeline не обязательно появляется в событиях Kubernetes:
например, неверное имя проверяется до применения изменений.

## Где найти подтверждения

Jenkins → номер сборки → Console Output / Artifacts.
Сохранённые копии: docs/runs/build-N-.../console.txt, build.json и archive/artifacts.
TRX содержит число успешных и неуспешных тестов и вывод нагрузочного теста.
smoke.json подтверждает статус Completed после запросов через Service.
deployment.json и image.json связывают запущенный образ с конкретной сборкой.
server.log содержит APP_MODE, Build version и операции приложения.

## Контрольные вопросы

1. Continuous Integration — регулярное объединение изменений в Git и автоматическая сборка с проверками.
2. Continuous Delivery — автоматическая подготовка проверенного артефакта к развертыванию; запуск развертывания может требовать подтверждения.
3. Continuous Deployment автоматически развёртывает прошедшие проверки изменения. Здесь после ручного запуска Job этап Deploy выполняется автоматически, отдельного подтверждения нет.
4. Pipeline — описанная последовательность этапов обработки изменения.
5. Jenkins — сервер автоматизации этих этапов и хранения результатов.
6. Job — настроенное задание Jenkins с определённым источником кода и правилами запуска.
7. Pipeline Job описывает многоэтапный процесс кодом, обычный Job может содержать отдельные настроенные шаги.
8. Jenkinsfile — файл описания Pipeline на Groovy DSL в Git-репозитории.
9. Restore восстанавливает зависимости .NET до сборки.
10. Тесты запускают до создания образа, чтобы не упаковывать и не развёртывать заведомо ошибочную версию.
11. При ошибке тестов команда возвращает ненулевой код; Test получает Failure, следующие обязательные этапы пропускаются.
12. Package собирает Docker-образ и сохраняет его имя, тег и технические сведения.
13. Deploy применяет настройки и новую версию образа в Kubernetes, ожидает обновление и проверяет доступность.
14. Jenkins обновляет образ через kubectl set image deployment/riot-server server=ИМЯ_ОБРАЗА.
15. rollout status ждёт завершения обновления; он не заменяет проверку бизнес-операций.
16. Jenkins нужен доступ к Kubernetes, потому что команды выполняются от его учётной записи, а не от имени пользователя терминала.
17. Poll SCM периодически проверяет Git и запускает задание при изменениях. В этой работе используется разрешённый ручной запуск.
18. Причины Failure: недоступный Git, ошибка restore/build/test, недоступный Docker, неправильный kubeconfig, образ или имя Deployment, неуспешный rollout или контрольный запрос.

## Важные детали реализации

NetworkTests запускает реальный TCP listener на свободном порту и отдельные клиентские соединения.
Интеграционный тест проверяет протокол и хранение; отдельные прежние тесты проверяют голосование,
репликацию и Pub/Sub. После развертывания smoke обращается к полноценному Server со всеми подсистемами.

Нагрузка: 20 параллельных задач, 200 запросов, затем контрольное чтение всех 20 созданных заказов.
Итоговое контрольное чтение не включено в показатель Requests=200. Число ошибок проверяется утверждениями,
а время и скорость записываются в отчёт без обещания конкретной производительности.

Jenkinsfile не содержит паролей и токенов. Приватные файлы установленного Jenkins расположены вне проекта.
При запуске Jenkins из IDE возможна некорректная унаследованная настройка Git; запускать его из обычного PowerShell.

Текущая история Jenkins ограничена четырьмя записями: #18 SUCCESS, #19 Test FAILURE, #20 Deploy FAILURE, #21 SUCCESS. Исходные тесты сохранены, 53/53 прошли в финальном запуске.

По предоставленному примеру добавлены scripts/Deploy.ps1, scripts/Start-Jenkins.ps1 и scripts/Initialize-Jenkins.groovy. Agent использует метку windows-lab10, команды bat выводятся в UTF-8. Отчёты и deploy.log сохраняются в results/BUILD_NUMBER и публикуются как Artifacts. В отличие от примера используется TCP автосервиса и Docker Desktop, а не HTTP доставки и Minikube.
