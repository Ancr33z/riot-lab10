# ЛР10 по предоставленному примеру — 03.12.2026

Структура: Jenkinsfile, scripts/Deploy.ps1, scripts/Start-Jenkins.ps1,
scripts/Initialize-Jenkins.groovy. Используется автосервис, TCP:5009 и Docker Desktop.
HTTP-сервис доставки, Minikube, чужие имена проектов и порт 8090 из примера не перенесены.
Данные входа Jenkins сохранены, интерфейс остаётся на http://127.0.0.1:8081/.

Client, Server и все исходные тесты не изменены относительно cd3ba44.
Исходный набор: 51 unit/регрессионная проверка + одна интеграционная + одна нагрузочная = **53**.
В финальной сборке все 53 прошли. Нагрузка: `Clients=20 Requests=200 Errors=0 ElapsedMs=1277,4 RequestsPerSecond=156,6`.

## Четыре записи Jenkins

| Сборка | Сценарий | Фактический результат |
|---|---|---|
| #18 | Полный Pipeline по новой структуре | SUCCESS; 53/53; образ с номером и commit; rollout и четыре TCP-операции через Service |
| #19 | Намеренно ошибочный результат одного исходного теста | FAILURE на Test; Package и Deploy пропущены; образ для #19 не создан |
| #20 | Тест восстановлен, имя Deployment временно неверное | 53/53; образ создан; Deploy FAILURE с NotFound до изменения ресурсов; оставался сервер #18 |
| #21 | Правильная конфигурация восстановлена | SUCCESS; 53/53; один готовый Pod; четыре операции через Service, итог Completed |

В истории Jenkins ровно четыре записи (#18–#21); buildDiscarder хранит только последние четыре.
Нумерация не сбрасывается, теги образов не повторяются.
Финальный образ: `riot-lab10-server:lab10-21-6fd0718b`. Commit: `6fd0718b8b6e983fe645a75d330aa6982d1711ac`.
Тег содержит BUILD_NUMBER и первые восемь символов commit.
Deploy дополнительно сверяет Release из Server/Program.cs с журналом запущенного сервера.

## Что проверено в файлах запуска

Start-Jenkins.ps1 реально запустил установленный Jenkins с Java 21. При загрузке Jenkins
выполнил Initialize-Jenkins.groovy, выставил метку windows-lab10 и настроил Pipeline from SCM.
Пароли, роли и настройки защиты не отключались. Git доступен через локальный read-only git daemon.
Jenkinsfile получил код через Git, восстановил зависимости, собрал решение, запустил три категории
тестов, создал образ и вызвал Deploy.ps1. Ручной Build Now разрешён условием; Poll SCM не включён.

Deploy использует локальное хранилище образов Docker Desktop, обновляет Deployment,
ожидает rollout, проверяет версию, создаёт заказ, назначает механика, начинает и завершает ремонт.
Временный порт выбирается автоматически; port-forward завершается в finally.
Start-Transcript сохраняет отдельный deploy.log, в том числе при ошибке Deploy.

## Подтверждения

[Jenkins](http://127.0.0.1:8081/job/riot-lab10/): #18–#21, Console Output и Artifacts.
Локальные копии: [example-runs](example-runs/), сводка [results.json](example-runs/results.json).
В каталогах сборок находятся build.json, console.txt и artifacts.zip.
Внутри ZIP: archive/results/НОМЕР/tests/*.trx, image.json, deployment.json, smoke.json,
server.log, events.txt и deploy.log, если этап их создал. В #19 артефактов Package/Deploy нет.
Проверки отсутствия ошибочного образа и сохранения предыдущего сервера: failure-checks.json.
Старые каталоги docs/runs и docs/jenkins-four-builds — архив, не текущие записи Jenkins.

Ограничения: одна машина, ручной запуск Job, собственная SQLite каждого Pod в emptyDir.
Сохранность данных при замене Pod, предельная производительность и автоматический rollback не заявляются.
