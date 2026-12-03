# Фактические результаты ЛР10 — 02.12.2026

Последний проверенный Pipeline: [riot-lab10 #8](http://127.0.0.1:8081/job/riot-lab10/8/), **SUCCESS**.
Исходный commit: f158882. Рабочие документы могут быть закоммичены отдельно после проверки; это не меняет код образа.
Контекст docker-desktop, namespace lab10. Docker-образ riot-lab10-server:8.

## Что реально выполнено

- Создан локальный рабочий Git-репозиторий main и bare-репозиторий origin.
- Изменения отправлялись git push; Jenkins получал их через git://127.0.0.1:9418/lab10.git.
- Установлены Jenkins LTS 2.580.3 и отдельная Java 21.0.13.1, настроено задание Pipeline from SCM.
- Checkout, Restore, Build, Test, Package и Deploy выполнены в настоящем Jenkins.
- Unit/регрессионные: 51/51; интеграционные: 1/1; нагрузочные: 1/1. Всего 53/53.
- Нагрузка: `Clients=20 Requests=200 Errors=0 ElapsedMs=713,1 RequestsPerSecond=280,5`. После 200 запросов выполнено дополнительное контрольное чтение всех 20 заказов.
- Docker-образ создан Jenkins и доступен локальному Kubernetes через image store Docker Desktop.
- Deployment обновлён, rollout завершён, Pod готов, readyReplicas=1, image=riot-lab10-server:8.
- Через Service выполнены создание заказа, назначение механика, начало и завершение ремонта. Итог Completed.
- Новая версия подтверждена строками Release: lab10-v2 и Build version: riot-lab10-server:8 в журнале нового Pod.

## Ошибка теста — сборка #4

В настоящем тесте временно заменили ожидаемое большинство для пяти узлов с 3 на 4.
Создали commit 09f9a7c, отправили в origin и запустили Pipeline. Один тест упал,
dotnet test вернул код 1. В Console Output: Package skipped due to earlier failure(s),
Deploy skipped due to earlier failure(s). Образ riot-lab10-server:4 отсутствует.
Тест восстановлен: правильное ожидаемое значение 3.

## Ошибка конфигурации Deploy — сборка #5

В Jenkinsfile временно указали DEPLOYMENT=riot-server-missing, создали commit 1a38c50 и отправили в origin.
Все 53 проверки прошли, Package создал образ :5. На Deploy обнаружено несовпадение имени
с deployment.yaml, Pipeline завершился FAILURE до изменения ресурсов. Имя восстановлено в riot-server.
Предыдущая рабочая версия осталась доступной. Автоматический rollback не реализован и не заявляется.

## Новая версия и окончательное восстановление

После исправления конфигурации сборка #6 прошла. В информационной строке обнаружили ошибку
кодировки при подготовке исходника, восстановили UTF-8 и добавили Release: lab10-v2.
Исправленная версия проверена в #7. В #8 дополнительно проверена запись отчётов в UTF-8.
Итоговый корректный Pipeline: #8 SUCCESS; в исходниках не оставлены искусственные ошибки.

## Первоначальная проблема среды

В #1 Checkout завершился ошибкой missing config value GIT_CONFIG_VALUE_0: процесс Jenkins
унаследовал неполную настройку Git от среды запуска. Jenkins перезапущен с чистым окружением Git.
Последующий #2 стал первым полным успешным запуском. Обычный запуск предусмотрен из PowerShell пользователя.

## Файлы подтверждений

Основные каталоги: build-1-environment-failure, build-2-success, build-4-test-failure,
build-5-deploy-failure, build-8-final-success в docs/runs. Полная история также сохранена в Jenkins.

В каждом каталоге: console.txt и build.json; где созданы артефакты — artifacts.zip и archive/artifacts.
Для #8: tests/unit.trx, tests/integration.trx, tests/load.trx, image.json, deployment.json,
smoke.json, server.log, events.txt и сведения о Kubernetes. Последние отчёты записаны в UTF-8.
Сводка: [results.json](runs/results.json). Таблицы: [tables.md](tables.md).

Ограничения: одна машина, ручной запуск Job, собственная SQLite каждого Pod в emptyDir.
Нагрузочный результат относится к этому короткому эксперименту; обещания производительности нет.
Сохранность данных при замене Pod и работа при отказе компьютера не заявляются.

## Упрощение 03.12.2026

Отдельные Deploy.ps1, Smoke.ps1 и Start-Jenkins.ps1 удалены. Команды развертывания и проверки через Service находятся непосредственно в Jenkinsfile, команды запуска Jenkins — в README. В текущих исходниках .ps1 нет.

[Сборка #9](http://127.0.0.1:8081/job/riot-lab10/9/) проверила эту версию: SUCCESS, 53/53 проверки, образ riot-lab10-server:9, успешный rollout, Pod Running 1/1. Четыре операции через Service завершились статусом Completed. Подтверждения: docs/runs/build-9-inline-success. Предыдущие результаты выше относятся к версии до упрощения.
