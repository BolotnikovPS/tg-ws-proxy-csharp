# Аудит репозитория tg-ws-proxy-csharp и роадмап улучшения

> Исполнитель: product-analyst (t2, improvement-roadmap). Дата среза: 2026-11-28.
> Метод: фактическая проверка локального репозитория (`git`, `glob`, `read`, `grep`) + выводы t1 (docs/research/competitor-analysis.md).
> Все утверждения ниже подтверждены командами/файлами, а не предположениями.

## 0. Резюме (TL;DR)

Функционально и инженерно проект **сильнее** любого C#-аналога и ряда серверных конкурентов: ~63 тыс. строк C# в ~260 файлах, Clean-слойка (Domain/Application/Infrastructure/Host), ~660 тестов ([Fact]/[Theory]), BenchmarkDotNet, OpenTelemetry + Prometheus + health-checks + Swagger, multi-token + ACL + rate-limit + per-IP статистика, встроенный WEB-proxy bridge и уникальный Bot API gateway (нативный MTProto). Production-grade Docker (multi-arch, non-root, HEALTHCHECK, healthcheck-скрипт без apt-слоя).

Но **вся эта ценность невидима снаружи**: default-ветка `main` отстаёт от реальной работы (`new/3.2.0`), CI триггерится только на `main` и потому фактически спит, корневого README нет (docs/README.md — только RU, 0 скриншотов/бейджей), релизы — только beta (beta1…beta9), нет CHANGELOG/CONTRIBUTING/SECURITY/CODEOWNERS, нет release-воркфлоуа, .NET-анализаторы отключены. Это в точности совпадает с главным риском из t1: «не функционал, а позиционирование и видимость».

Вывод: приоритет — **не новые фичи, а конверсия уже написанного кода в тракцию** (визуальность, стабильный релиз, CI на реальной ветке, англоязычный лендинг).

## 1. Фактический аудит (проверено командами)

### 1.1 Структура и метаданные
- Корень: `TgWsProxy.slnx` (современный XML-формат решения), `Dockerfile`, `config.example.json`, `Directory.Build.props`, `Directory.Packages.props`, `LICENSE`, `.editorconfig`, `.gitattributes`, `.gitignore`, `.dockerignore`, `icon.ico`.
- Каталоги: `src/`, `tests/`, `benchmarks/`, `docs/`, `DockerCompose/`, `certs/`, `tools/`, `.github/`, плюс локальные служебные `.secrets/`, `.upstream-reference/`, `.qwen/`, `.agent-teams/`, `logs/`, `.vs/`.
- Слойка: `src/TgWsProxy.Domain` (33 файла), `TgWsProxy.Application` (52), `TgWsProxy.Infrastructure` (95), `TgWsProxy` (16: ASP.NET Core хост + `wwwroot/` = `index.html`/`app.js`/`site.css` без CDN и сборщика).
- Централизованное управление пакетами: `Directory.Packages.props` (Serilog, WolverineFx [in-process CQRS], prometheus-net, AspNetCore.HealthChecks, Swashbuckle, OpenTelemetry SDK+sinks, BenchmarkDotNet, xUnit+coverlet). `TreatWarningsAsErrors=true`.
- **README.md в корне отсутствует** (`Test-Path README.md` = `False`). GitHub подхватывает `docs/README.md` как fallback — страница рендерится, но только на русском (17 310 символов, 220 строк) и **без единого скриншота и бейджа**.

### 1.2 Отсутствующие community-файлы
- Нет `README.md` (корень), `CONTRIBUTING.md`, `SECURITY.md`, `CHANGELOG.md`, `CODEOWNERS`, issue/PR-шаблонов, `FUNDING.yml`, `dependabot.yml` (проверено `glob` по всему дереву).
- Единственные `CONTRIBUTING.md` / `CODEOWNERS` лежат в **gitignored** `.upstream-reference/` — это копии апстрима Flowseal как референс для портирования, не наши.

### 1.3 CI/CD и релизы
- Единственный workflow `.github/workflows/docker-build.yml`, два job:
  - `test`: `dotnet restore/build/test TgWsProxy.slnx` в Release, .NET 11;
  - `build-and-push`: multi-arch `linux/amd64,linux/arm64` через Buildx → Docker Hub `pboldev/tg-ws-proxy`, семвер-тегирование (`latest` только с `main`).
- **Триггер — только `main` (push+PR), теги `v*`/`[0-9]*`, workflow_dispatch.** Вся активная работа идёт на `new/3.2.0`, а `main` = `3.1.0` → **CI фактически не выполняется на реальной разработке**.
- Нет job'а lint/format (несмотря на `.editorconfig` и `dotnet format`), нет сбора покрытия (coverlet подключён, но `--collect:"XPlat Code Coverage"` в CI нет), нет GitHub Releases (`softprops/action-gh-release` и т.п. отсутствуют), SBOM/provenance явно отключены, нет Dependabot.
- Ветки: `main` (stale, `7772cb9 Merge PR #4 from new/3.1.0`), `new/2.1`, `new/3.0`, `new/3.0.2`, `new/3.1.0`, `new/3.2.0` (текущая), `new/dev`.
- Теги: `2.4`, `v2.3`, `3.0`, `3.0.0`, `3.0.1`, `3.0.2`, `3.0.2-beta1/2`, `3.1.0`, `3.2.0-beta1…beta9`. **Нейминг непоследователен** (часть с `v`-префиксом `v2.3`, часть без `2.4`/`3.0.0`). **Стабильного релиза нет — только beta.**
- Версия хранится **вручную в 3 местах**: `src/TgWsProxy/TgWsProxy.csproj` (`<Version>3.2.0-beta9</Version>`), `DockerCompose/docker-compose.yml` (`image: pboldev/tg-ws-proxy:3.2.0-beta9`), сниппет в `docs/docker.md`. Рассинхрон возможен.
- Хороший момент: используется Conventional Commits (`feat:`, `chore(release):`, `docs:`, `refactor:`, `chore(deps):`) — основа для автогенерации changelog уже есть, но не enforced (нет commitlint).

### 1.4 Тесты и бенчмарки
- Один тестовый проект `tests/TgWsProxy.Test`, ~71 tracked-файл, **662 вхождения `[Fact]`/`[Theory]`**. Покрытие по областям (по именам файлов): FakeTLS, CF-стратегия/воркер-пул, H2-кодек, MtProto crypto/outbound-фреймы, msg-container/splitter round-trip, **Bot API gateway** (sessions, send/update/webhook, rate-limiter, tiers, schema, album, file download, retry-after), **WEB-proxy** (relay, stream budget, sessions, links, bridge capability), конфиг (validator/update/file), DI-регистрация, корреляция, peer access control / rate limit / limiter, secret masking, serialization diagnostics.
- `InternalsVisibleTo` для тестового проекта настроен. Бенчмарки: `benchmarks/TgWsProxy.Benchmarks` (BenchmarkDotNet 0.15.8), `Program.cs` + `HotPathBenchmarks.cs`, `docs/benchmarks.md`.
- **Пробел:** `Directory.Build.props` содержит `EnableNETAnalyzers=false` — встроенный слой .NET-анализаторов (CA/IDE) **отключён**; качество держится на `TreatWarningsAsErrors` + стиле `.editorconfig`, без статического анализа в CI.

### 1.5 Безопасность и .gitignore-гигиена
- **Проверено `git ls-files`: секреты и локальные каталоги НЕ в git:** `certs/` (реальные `bridge.pfx`, `pboldev.pfx`, `bridge-local.*`), `.secrets/`, `.upstream-reference/`, `.agent-teams/`, `tests/_botapi-e2e/`, `logs/` — всё вне индекса. Паттерны `*.pfx/*.pem/*.cer/*.key`, `src/TgWsProxy/config.json`/`config.*.json` покрыты.
- **Пробел 1: `.qwen/` НЕ в `.gitignore`** (решающий тест: `Set-Content .qwen\probe.txt` → появился как `?? .qwen/probe.txt` в `git status --porcelain -uall`; `git check-ignore .qwen/probe.txt` вернул пусто). Каталог сейчас пуст, но стоит Qwen-инструменту что-то туда записать — файлы станут untracked и могут случайно уйти в коммит.
- **Пробел 2: строка 390 `.gitignore` содержит мусорный `\r`** в комментарии (`api_id/api_hash,\r`) — артефакт повреждённых окончаний строк; там же путаница с `check-ignore` по каталогу. Мелочь, но стоит перегенерировать файл с чистыми CRLF/LF.
- Позитив: `docs/README.md` и `docs/docker.md` явно документируют fail-closed `webApiToken`, non-root Docker, обязательность токена для публикации панели.

### 1.6 Документация
- 12 русскоязычных документов (~137KB): README, run, configuration, web-api, telegram, docker, diagnostics, logging, architecture, build, benchmarks, bot-api + `prompts/` (REQUIREMENTS/PLAN/DESIGN, AI-происхождение) + `research/` (t1).
- `docs/README.md` — очень подробный (возможности, как работает, панель, `/metrics`, «Отличия от upstream»), с честным WARNING об использовании ИИ.
- **Пробелы:** 0 английских доков, 0 скриншотов/бейджей; `docs/build.md` — всего 10 строк (как гонять тесты/покрытие/бенчмарки — не расписано); раздел «Отличия от upstream» — фактически самое уникальное, но похоронено в глубине.

### 1.7 Docker
- Production-grade: `--platform=$BUILDPLATFORM` + кросс-сборка по `TARGETARCH`, non-root (`USER $APP_UID`), том `/app/config`, `HEALTHCHECK` на `/healthz/ready` через встроенный `/dev/tcp` (без apt-слоя), `healthcheck.sh`.
- **Мелкая несостыковка:** `Dockerfile` → `EXPOSE 8081` с комментарием «8081 — Web API и панель», но приложение внутри слушает порт `80` (подтверждено `docs/docker.md`, комментарием в compose и `config.docker.json`), а compose маппит `8081:80`. `EXPOSE 8081` вводит в заблуждение. В таблице `docs/README.md` панель показана как `127.0.0.1:80`, что для docker-пользователя (порт хоста `8081`) сбивает с толку.

## 2. (а) Приоритизированный backlog улучшений

Оценка: **S** ≤1 день, **M** 1–3 дня, **L** >3 дней.

### P0 — блокеры видимости и доверия (делать немедленно)
| # | Действие | Обоснование (факт) | Трудоёмкость |
|---|---|---|---|
| P0-1 | **Корневой `README.md` как EN-лендинг** (одна строка-питч, бейджи CI/Docker/stars/license/release/.NET, 2–3 скриншота панели+метрик+токенов, one-line Docker, EN-quickstart, «чем отличается»: web-first + WEB-proxy + Bot API gateway; ссылки на RU-доки) | README.md в корне отсутствует; docs/README.md — RU-only, 0 скриншотов/бейджей; t1: главный риск = видимость, «нет EN-доков/скриншотов/бейджей» | S–M |
| P0-2 | **Переключить default-ветку на `new/3.2.0` или регулярно мержить в `main`** (чтобы GitHub-страница и CI отражали живое состояние) | `origin/HEAD=main`, `main=3.1.0`, работа на `new/3.2.0` (beta9); CI триггерится только на `main` → спит | S |
| P0-3 | **Запустить CI на реальной ветке**: `on.push.branches: [main, new/**]` + job `dotnet format --verify-no-changes` + сбор покрытия (`--collect:"XPlat Code Coverage"` + артефакт/бейдж) | единственный CI — только `main`; формата/покрытия в CI нет; `.editorconfig` есть, но не проверяется | M |
| P0-4 | **Первый стабильный релиз 3.2.0** (выйти из beta): стабильный тег + GitHub Release с release notes | теги — только `3.2.0-beta1…beta9`; t1: «только beta-релизы» = риск доверия | S |

### P1 — инфраструктура роста (в течение 1–2 недель)
| # | Действие | Обоснование (факт) | Трудоёмкость |
|---|---|---|---|
| P1-1 | **CHANGELOG.md + release-воркфлоу**: автогенерация notes из Conventional Commits, создание GitHub Release по тегу; опционально дублировать образ в `ghcr.io` (GH-native discoverability) | Conventional Commits уже используются, но CHANGELOG нет, релиз-воркфлоу нет (только Docker push); конкуренты (tproxy-relay, teleproxy) имеют CHANGELOG/релизы | M |
| P1-2 | **CONTRIBUTING.md + issue/PR-шаблоны + CODEOWNERS** (за образец взять копии апстрима из `.upstream-reference/.github/`) | этих файлов нет; апстрим имеет образцовый набор (issue-шаблоны, CODEOWNERS, автобот) | S |
| P1-3 | **SECURITY.md + security policy**, включить GH secret scanning / Dependabot alerts | файла нет; нет заявленной политики отчёта об уязвимостях | S |
| P1-4 | **Dependabot** на центральные версии (`Directory.Packages.props`, 20+ зависимостей) | файла нет; затухание из-за устаревших зависимостей — причина смерти mtprotoproxy/seriyps (t1) | S |
| P1-5 | **Единый источник версии**: бампить из тега (скрипт/workflow обновляет csproj + compose + docs) или вынести версию только в `Directory.Build.props` | версия вручную в 3 местах (csproj, compose, docs/docker.md) | M |
| P1-6 | **Включить .NET-анализаторы**: `EnableNETAnalyzers=true` + `AnalysisMode=Recommended`, оценить поток CA/IDE-ворнингов (сначала замер, потом fixing или локальное понижение уровня) | `Directory.Build.props`: `EnableNETAnalyzers=false` при `TreatWarningsAsErrors=true` | M–L |
| P1-7 | **Comparison-страница + QR/ссылка-демо** в духе teleproxy: «наш vs mtg / telemt / teleproxy / tproxy-relay» | t1: teleproxy растёт на docs-сайте+Comparison+one-click; у нас 0 скриншотов | M |

### P2 — полировка и стратегические вложения
| # | Действие | Обоснование (факт) | Трудоёмкость |
|---|---|---|---|
| P2-1 | Починить `Dockerfile` `EXPOSE 8081` → `80` (или прокомментировать) и уточнить порт панели для docker-пользователей в `docs/README.md` | EXPOSE 8081 vs фактический порт 80; таблица README вводит в заблуждение | S |
| P2-2 | Гигиена `.gitignore`: добавить `.qwen/`, перегенерировать строку 390 (убрать `\r`) | probe-тест: `.qwen/` не покрыт; в строке 390 зашит `\r` | S |
| P2-3 | Расширить `docs/build.md` (10 строк): как гонять тесты, собирать покрытие, запускать бенчмарки | build.md — 10 строк, покрытие/бенчмарки не описаны | S |
| P2-4 | **Опубликовать Bot API gateway как NuGet-пакет** (ядро Domain/Application уже выделено) | уникальная фича, которой нет ни у кого (t1); layering готов; аудитория .NET-разработчиков | L |
| P2-5 | **Anti-DPI глубина**: doppelganger/статистическая эмуляция (mtg), DRS (teleproxy) | наш FakeTLS = паритет апстрима; mtg/telemt глубже (t1) | L |
| P2-6 | EN-зеркало ключевых доков (bot-api, web-api, docker, run) после стабилизации RU | 0 EN-доков; t1 red line: не дублировать всё, начать с лендинга | M |

## 3. (б) Роадмап развития фич (что строить дальше и почему)

Ключевая развилка: почти все дифференциаторы **уже написаны** — их надо не строить, а довести до релизной формы и показать. Поэтому роадмап идёт от «упаковка существующего» к «новой глубине».

**Этап 1 — Конверсия (0–2 недели).** Не код, а видимость: EN-лендинг (P0-1), стабильный релиз (P0-4), живой CI/default-ветка (P0-2,3), CHANGELOG/релизы (P1-1). Цель — чтобы первые посетители увидели актуальный продукт, а не beta на мёртвой ветке.

**Этап 2 — Довести уникальные фичи до готовности (2–6 недель).**
- **Bot API gateway** (нативный MTProto) — **#1 пустая ниша, никто не делает**. В коде уже много: сессии, send/update/webhook, tiers, schema, album/file, retry-after, `bot-api.md`, `REQUIREMENTS-BOT-API.md`, `PLAN-BOT-API-10.5.md`. Действие: закрыть план 10.5, стабилизировать, задокументировать EN, добавить e2e-смоук против реального API (по образцу уже имеющихся `tests/_botapi-e2e/`).
- **WEB-proxy bridge** — уже реализован (carrier-режимы https/websocket, ссылки-приглашения, HMAC-capability, лимиты). Действие: закрепить «WEB-proxy за один контейнер + один PFX» как месседж, смоук в CI, EN-док.

**Этап 3 — Пакетирование для .NET (1–2 месяца).** Опубликовать переиспользуемые сборки (ядро прокси / Bot gateway) в NuGet — превращает проект из «ещё одного прокси» в «библиотеку MTProto для .NET» и использует пустоту C#-ниши (t1 §8 P1).

**Этап 4 — Глубина и product layer (2+ месяца).** Anti-DPI (doppelganger/DRS), Comparison-страница, видео/gif онбординга, EN-зеркало доков.

**Чего НЕ делать (red lines из t1):** не соревноваться с апстримом за десктоп-потребителя (tray/автообновление), не клонировать «просто серверный MTProto» mtg/telemt, не переводить всю документацию вручную до стабилизации RU.

## 4. (в) Рекомендации по структуре репозитория

**Корень — добавить:**
- `README.md` (EN-лендинг, см. P0-1) + каталог `docs/img/` для скриншотов;
- `CHANGELOG.md`, `CONTRIBUTING.md`, `SECURITY.md`, `CODEOWNERS`;
- `Directory.Build.props` оставить единым источником версии (или штамповать из тега).

**`.github/` — добавить:**
- `ISSUE_TEMPLATE/` (bug / feature / config-вопрос — по образцу апстрима), `PULL_REQUEST_TEMPLATE.md`;
- `dependabot.yml` (обновления `Directory.Packages.props`);
- `workflows/`: `ci.yml` (build+test+format+coverage на `main` и `new/**`), `release.yml` (по тегу → GitHub Release + notes из Conventional Commits; опционально ghcr-образ). Текущий `docker-build.yml` оставить для Docker-публикации или объединить.

**CI-политика:**
- гонять тесты/формат на всех ветках разработки, а не только `main`;
- собрать покрытие и опубликовать бейдж; зафиксировать минимум (например, не падать ниже текущего уровня).

**`.gitignore`:**
- добавить `.qwen/`; перегенерировать файл с чистыми окончаниями строк (убрать `\r` на строке 390).

**Docker:**
- согласовать `EXPOSE` с фактическим портом (80), поправить подсказку порта панели для docker-сценария.

**Документация:**
- `docs/README.md` оставить как полный RU-мануал; из корневого EN-README дать на него ссылку;
- `docs/build.md` расширить (тесты/покрытие/бенчмарки) или перенести в `CONTRIBUTING.md`;
- `docs/prompts/` (AI-requirements/планы) — либо пометить как внутренние design-notes, либо вынести в `docs/design/`, чтобы не шумели в публичном дереве.

**Не менять (сильные стороны):** слойка src/, централизованные пакеты, `.slnx`, wwwroot без CDN, multi-arch non-root Docker, структура `docs/`, Conventional Commits, MIT с указанием Flowseal.

## 5. Связка с t1 (competitor-analysis)
- Подтверждён фактами т1 риск «видимости» — и локализован до конкретных файлов: README (нет корневого), CI (только main), ветки (main stale), релизы (beta-only), отсутствие CHANGELOG/CONTRIBUTING/SECURITY/бейджей/скриншотов.
- Перенесено из конкурентов в backlog: CHANGELOG+релизы (tproxy-relay), Comparison+one-click+QR (teleproxy), многоязычный лендинг и продуктовый месседж (mtproto.zig), `doctor`-диагностика и док-конфиг (mtg — кандидат в P2-идею: `tg-ws-proxy doctor`), еженедельный темп релизов (telemt).
- Роадмап фич (Bot API gateway → WEB-proxy → .NET-пакет → anti-DPI) повторяет приоритет пустых ниш t1 §8: Bot API (никто) → WEB-proxy без инфраструктуры (1 конкурент 2★) → панель+observability+multi-token (никто в серверном сегменте).
