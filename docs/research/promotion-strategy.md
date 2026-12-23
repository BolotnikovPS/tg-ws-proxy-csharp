# Стратегия продвижения tg-ws-proxy-csharp на GitHub

> Исполнитель: growth-strategist (t3, promotion-strategy). Дата: 2026-11-28.
> Базируется на: `docs/research/competitor-analysis.md` (t1, срез 2026-11-28) + инспекция репозитория.
> Источники свежих практик: web_search недоступен в этой сессии (HTTP 402), поэтому рекомендации опираются на конкурентный срез и стабильные практики GitHub (описаны как проверяемые, без экзотики).

## 0. Диагноз (почему 2★ при сильном функционале)

Проблема не в коде, а в **видимости и первом впечатлении**. Конкретные разрывы, подтверждённые инспекцией репозитория:

| Разрыв | Факт |
|---|---|
| Нет корневого README | README лежит в `docs/README.md`, GitHub показывает его как fallback, только RU, 0 скриншотов/бейджей |
| Нет стабильного GitHub-релиза | Стабильные теги (`3.0.1`, `3.0.2`, `3.1.0`) есть, но как GitHub Releases опубликованы только `3.2.0-beta1…beta9` |
| Не-default ветка | Работа на `new/3.2.0`, default `main` = 3.1.0; CI/Docker-push завязан на `main` и теги |
| Нет метаданных | Нет описания/topics/website/social preview |
| Нет community-каркаса | Только `.github/workflows/docker-build.yml`; нет issue/PR-шаблонов, CONTRIBUTING, CoC, labels, FUNDING |
| Нет CHANGELOG | История версий только в тегах/релизнотах beta |
| Доки только RU | 12 документов (~137KB), ни одного EN |

Позиционирование (из t1): **«web-first MTProto/WEB-прокси-аппарат + Bot API gateway для self-hosted и .NET-стека»**. Три дифференциатора по убыванию «пустоты ниши»: **Bot API gateway → встроенный WEB-proxy без внешней инфраструктуры → web-панель + observability + multi-token**.

Стратегия ниже переводит эти дифференциаторы в видимость. Приоритеты: **P0** — блокеры конверсии (первые 1–2 недели), **P1** — системный рост (2–6 недель), **P2** — масштабирование (2–3 месяца). Трудоёмкость: **S** ≤ 2 ч, **M** 0.5–1 день, **L** 1–3 дня, **XL** неделя+.

---

## 1. First impression — корневой README (P0, L)

### Что делать
Создать корневой `README.md` (EN как основной, с ссылкой на RU-доки) — это первый и единственный экран конверсии. Русские доки остаются в `docs/`, переводить их целиком **не нужно** (красная линия t1: сначала RU стабилизируются, потом EN-лендинг).

**Шаблон структуры (сверху вниз):**

```
1. Название + однострочное позиционирование + логотип (PNG, перегенерировать из icon.ico)
2. Строка бейджей (license, stars, forks, release, docker pulls, CI, .NET)
3. Один абзац «что это» + 3 дифференциатора буллетами
4. Quickstart: docker run одной командой + dotnet run (для разработчиков)
5. 2–3 скриншота: веб-панель, страница метрик, генерация tg://proxy-ссылки
6. Сравнительная таблица vs mtg / telemt / teleproxy / tproxy-relay
7. Ссылки на полные доки (docs/)
8. Roadmap / статус
9. License + атрибуция upstream Flowseal/tg-ws-proxy
```

**Готовая заготовка бейджей (shields.io), вставить как есть:**

```markdown
![License](https://img.shields.io/github/license/BolotnikovPS/tg-ws-proxy-csharp)
![Stars](https://img.shields.io/github/stars/BolotnikovPS/tg-ws-proxy-csharp?style=social)
![Release](https://img.shields.io/github/v/release/BolotnikovPS/tg-ws-proxy-csharp)
![Docker Pulls](https://img.shields.io/docker/pulls/pboldev/tg-ws-proxy)
![.NET](https://img.shields.io/badge/.NET-11-512BD4)
![CI](https://img.shields.io/github/actions/workflow/status/BolotnikovPS/tg-ws-proxy-csharp/docker-build.yml)
```

**Готовый one-liner для Quickstart** (проверить перед публикацией — образ `pboldev/tg-ws-proxy`, порты панели 80 и прокси 1443):

```bash
docker run -d --name tg-ws-proxy \
  -p 80:80 -p 1443:1443 \
  -v $PWD/config:/app/config \
  pboldev/tg-ws-proxy:latest
```

> Обязательно сверить точную команду с `docs/docker.md` и `DockerCompose/` (монтирование конфига, UID 1654, переменные) — не публиковать вслепую.

### Зачем
Более 90% посетителей решают «стоит ли смотреть» за первые 10 секунд по README. Сейчас они видят RU-текст без картинок и бейджей — и уходят. README-лендинг — это одновременно витрина, SEO-страница и инструкция.

### Ожидаемый эффект
Прямо повышает конверсию «посетитель → звезда → установка». Снимает главный риск из t1. Скриншот панели визуально доказывает уникальность (у mtg/telemt/teleproxy панели нет).

### Трудоёмкость / приоритет
L (скриншоты + таблица + правка текста) · **P0**.

---

## 2. GitHub metadata — description, topics, website, social preview (P0, S)

### Что делать
В репозитории **Settings → General**:

- **Description** (≤350 симв., на EN):
  > `Web-first Telegram MTProto→WebSocket proxy for .NET: web panel, multi-token ACL, built-in WEB browser-relay, native Bot API gateway, Prometheus/OpenTelemetry. Docker-ready.`

- **Topics** (до 20, это поисковый механизм GitHub):
  `telegram`, `telegram-proxy`, `mtproto`, `mtproto-proxy`, `websocket`, `proxy`, `dotnet`, `csharp`, `aspnet-core`, `self-hosted`, `docker`, `bot-api`, `opentelemetry`, `prometheus`, `censorship-circumvention`, `homelab`, `obfuscation`

- **Website**: на первом этапе — `https://hub.docker.com/r/pboldev/tg-ws-proxy` (или ссылка на README). На P2 — GitHub Pages лендинг (см. §7).
- **Social preview**: загрузить OG-изображение **1280×640 px** (коллаж «логотип + скриншот панели + название»). Без него ссылка на репозиторий в соцсетях/Telegram/Discord показывает пустую карточку — это прямая потеря кликов.
- **License**: уже MIT — оставить, убедиться что `LICENSE` в корне (есть).
- Проверить **Settings → Social preview** и карточку ссылки в приватном чате перед анонсами.

### Зачем
GitHub-поиск и рекомендации («People also starred») работают по description+topics. Сейчас проект фактически невидим в поиске по `mtproto proxy language:C#`. Social preview напрямую влияет на CTR при расшаривании.

### Ожидаемый эффект
Появление в выдаче по ключевым запросам (`telegram proxy csharp`, `mtproto proxy dotnet`, `bot api gateway`), рост органических переходов, приличная карточка при расшаривании.

### Трудоёмкость / приоритет
S (30–60 мин) · **P0**.

---

## 3. Релизы, CHANGELOG, versioning, Docker Hub (P0, M)

### Что делать
1. **Опубликовать стабильный релиз `3.2.0`** как GitHub Release (сейчас стабильный тег существует, но опубликованы только beta). Release notes — на EN+RU, с секциями: Changes, Docker (`docker pull pboldev/tg-ws-proxy:3.2.0`), Upgrade notes.
2. **Ввести семантическое версионирование** (SemVer 2.0) — уже частично есть (`3.2.0-beta9`); зафиксировать правила в `CONTRIBUTING.md`: `MAJOR.MINOR.PATCH`, `-beta.N` для пре-релизов.
3. **Создать `CHANGELOG.md`** в формате Keep a Changelog (заголовки `Added/Changed/Fixed/Deprecated/Removed/Security`). Заполнить задним числом от 3.0 до 3.2.0 по тегам/коммитам.
4. **Навести порядок с ветками** (выбрать один из двух):
   - Вариант A (рекомендуется): влить `new/3.2.0` в `main` и дальше работать в `main` (trunk-based), pre-release через теги `-beta.N`.
   - Вариант B: переключить **default branch на `new/3.2.0`** в Settings, а `main` держать как «последний стабильный».
   - Цель одна: GitHub-страница, CI и Docker `latest` должны отражать живое состояние, а не отставать на версию.
5. **Связать Docker Hub**: убедиться, что релиз-триггер пушит `3.2.0` + `3.2` + `latest` (схема уже описана в `docs/docker.md`). Добавить в release notes строку с pull-командой.
6. (Опц.) Авто-релиз из GitHub Actions: при пуше тега `v*` собирать и прикладывать бинарники + обновлять CHANGELOG. Отложить до P1, если нужна скорость.

### Зачем
«Только beta» = сигнал «нестабильно» для self-hosted аудитории. Стабильный релиз + CHANGELOG — это социальное доказательство и триггер для «Show HN»/Reddit (там просят changelog). Правильная ветка чинит CI/Docker-связку.

### Ожидаемый эффект
Повышение доверия и установок; релиз с ченжлогом — обязательное условие для постов в r/selfhosted и HN. Порядок веток убирает путаницу «что на самом деле актуально».

### Трудоёмкость / приоритет
M · **P0** (публикация 3.2.0 + ветки — критично; CHANGELOG задним числом можно доделать в P1).

---

## 4. Community — шаблоны, CONTRIBUTING, CoC, labels, good first issue (P1, M)

### Что делать
В каталог `.github/`:

1. **Issue-шаблоны** (`.github/ISSUE_TEMPLATE/`):
   - `bug_report.yml` (форма: версия, ОС/Docker, лог из `docs/diagnostics.md`, конфиг без секретов)
   - `feature_request.yml`
   - `config.yml` (blank issue + ссылка на Telegram/обсуждения)
   - По образцу upstream Flowseal, но проще — без автобота на старте.
2. **PR-шаблон** (`.github/pull_request_template.md`): чеклист (тесты, формат, changelog-строка, доки).
3. **`CONTRIBUTING.md`**: как собрать (ссылка на `docs/build.md`), как запустить тесты, стиль кода (`.editorconfig` уже есть), правила версионирования и CHANGELOG, как предлагать фичи.
4. **`CODE_OF_CONDUCT.md`**: взять Contributor Covenant v2.0 (одна ссылка, стандарт).
5. **Labels** (создать в Issues → Labels): `good first issue`, `help wanted`, `bug`, `enhancement`, `documentation`, `question`, `docker`, `web-proxy`, `bot-api`, `observability`, `upstream-sync`.
6. **Заранее открыть 4–6 «good first issue»** — маленькие, без контекста домена:
   - «Добавить badge X в README»
   - «Перевести docs/configuration.md → EN» (по одной секции)
   - «Пример docker-compose для VPS с HTTPS»
   - «Написать unit-тест на валидацию конфига (краевые случаи)»
   - «Обновить CHANGELOG по релизу 3.2.0»
7. (Опц., P2) `FUNDING.yml` (GitHub Sponsors) и `CODEOWNERS`.

### Зачем
`good first issue` + шаблоны = механизм превращения «зрителя» в «контрибьютора». Шаблон бага сразу собирает версию/лог и экономит время мейнтейнера. CoC — требование многих awesome-листов и знак зрелости.

### Ожидаемый эффект
Снижение барьера первого контрибута, рост закрытых PR, попадание в «first-timers-only» поиск GitHub. Целевой эффект — 1–3 внешних контрибьютора за 3 месяца.

### Трудоёмкость / приоритет
M · **P1**.

---

## 5. SEO и контент (P1→P2, L, регулярно)

### Что делать (по каналам)

**RU-каналы:**
1. **Habr** — 2–3 статьи с упором на уникальность, а не «ещё один прокси»:
   - «TG WS Proxy на C#: web-панель, multi-token и Bot API gateway, которых нет у mtg/telemt» (сравнительный разбор) — **первой**.
   - «Как мы сделали Bot API gateway на нативном MTProto» (технический deep-dive).
   - «Запускаем Telegram-прокси одним контейнером: observability из коробки» (Prometheus/OTel/health).
2. **Telegram-каналы**: завести канал проекта (release-ноты, changelog, ответы); кросс-посты в тематические чаты (обход блокировок, .NET/C# RU, self-hosted).

**EN-каналы:**
3. **dev.to** — переводы/адаптации: «Building an MTProto proxy in C#: architecture and observability», comparison vs mtg.
4. **Reddit** (осторожно, прозрачно, по правилам self-promotion — не «голый» линк):
   - `r/selfhosted` — пост-витрина в духе teleproxy (что это, чем отличается, one-liner install, скриншоты).
   - `r/Telegram`, `r/dotnet`, `r/csharp` — технические посты про архитектуру/дифференциаторы.
5. **Сравнительные статьи с mtg / mtprotoproxy / telemt / teleproxy** — как отдельный evergreen-контент: таблица фич, где мы выигрываем (web-панель, multi-token+ACL, Bot API gateway, WEB-proxy без nginx). Источник правды — comparison table из README (§1), чтобы не поддерживать данные в двух местах.
6. **Страница-«Comparison»** в духе teleproxy.github.io/comparison (P2, GitHub Pages) — лучший SEO-якорь для запросов «mtg vs telemt vs …».

### Зачем
Это основной источник входящего трафика после того, как README приведён в порядок. Статьи и comparison-страница ранжируются в Google/GitHub и приводят аудиторию месяцами (в отличие от постов в ленте, живущих сутки).

### Ожидаемый эффект
Прямые переходы из Habr/dev.to/Reddit, обратные ссылки (backlinks) на репозиторий, рост поисковой выдачи по «telegram proxy csharp / bot api gateway mtproto». Один хороший Habr-пост в нише даёт сотни–тысячи просмотров.

### Трудоёмкость / приоритет
L на каждую статью (первая — **P1**, серия и EN-адаптации — **P2**). Comparison-страница — L, **P1** (можно сразу в README, сайт потом).

---

## 6. Рост звёзд — органические механики без накрутки (P1→P2)

### Что делать (и чего не делать)
**Легитимные рычаги:**
1. **Триггер установки в одну команду** — `docker run` one-liner + GIF онбординга (30 сек от pull до панели). Это главный вирусный крючок self-hosted.
2. **Каденция релизов** — как telemt (еженедельно) и Flowseal (1–3 недели): видимые релизы держат проект в «Trending» и фидах.
3. **Попадание в awesome-листы** (самый дешёвый долгосрочный приток): `awesome-selfhosted`, `awesome-dotnet`, `awesome-csharp`, тематические `awesome-telegram` / `awesome-mtproto`. Отправить PR с корректным описанием и ссылками (нужны: README, лицензия, скриншоты — всё из §1).
4. **Show HN / Hacker News** — один аккуратный пост при стабильном релизе (требует changelog + «what problem»). Не спамить.
5. **Cross-link из upstream** — вежливо предложить Flowseal упомянуть C#-порт в README/списке портов (это даёт целевой трафик 11.6k★ аудитории).
6. **Ответы на вопросы** — мониторить GitHub-поиск и Telegram-чаты по «mtproto proxy», помогать и упоминать проект только по делу (tproxy-relay-стиль «Admin API + бот» как пример активности).
7. **Стабильный Docker-образ** — Docker Hub pulls сам по себе соцдоказательство и канал поиска.

**Красные линии (не делать):**
- Не покупать звёзды/боты — нарушение ToS GitHub, бан репозитория, губит репутацию, звёзды без активности не дают ничего.
- Не делать взаимный накрут-обмен звёздами.
- Не спамить Reddit/TG одним и тем же линком — бан и минусовая репутация.
- Не соревноваться с Flowseal за десктоп-потребителя (из t1) — фокус на self-hosted/.NET.

### Зачем
Звёзды — прокси-метрика доверия и фактор ранжирования GitHub, но они приходят **как следствие** установки/видимости, а не наоборот. Органические механики масштабируются и не несут риска.

### Ожидаемый эффект
Awesome-лист даёт устойчивый фоновый приток; релизы + контент дают всплески. Реалистичные цели: см. §7.

### Трудоёмкость / приоритет
PR в awesome-листы — S каждый · **P1**; GIF онбординга — S · **P1**; Show HN — S · **P2**; мониторинг сообществ — M еженедельно · **P2**.

---

## 7. Метрики успеха (P1, S — настроить один раз)

### Что делать
Настроить дашборд (просто таблица/Notion) из бесплатных источников:
- **GitHub Insights → Traffic**: clones (уникальные клоны) и views, + **referring sites** (откуда приходят — показывает, какой канал работает).
- **Stars/forks** во времени (GitHub API).
- **Docker Hub pulls** (страница образа).
- **GitHub Insights → Contributors / Issues / PRs** — контрибуторы и closed rate.
- Внешние: просмотры/реакции Habr, dev.to, Reddit-постов (метрики платформ).

### Целевые значения (SMART, при условии выполнения P0 за 2 недели)

| Метрика | 30 дней | 90 дней | 180 дней |
|---|---|---|---|
| Звёзды | 20★ (от 2★) | 100★ | 300★ |
| Docker pulls | ≥ 50/нед | ≥ 150/нед | ≥ 400/нед |
| Уникальные клоны | ≥ 10/нед | ≥ 40/нед | ≥ 100/нед |
| Внешние контрибьюторы | 0–1 | ≥ 3 | ≥ 6 |
| Стабильные релизы | 1 (3.2.0) | +2 | +5 |
| Backlinks/переходы из контента | Habr 1 статья | dev.to + Reddit | сравнит. статьи + awesome |

### Зачем
Без цифр нельзя понять, какой из 7 каналов работает. «Referral sources» в Traffic прямо отвечает на вопрос «стоит ли продолжать Habr или Reddit». Цели держат темп (главный фактор успеха telemt/Flowseal — каденция).

### Ожидаемый эффект
Обратная связь для перераспределения усилий каждые 2–4 недели, отказ от неработающих каналов.

### Трудоёмкость / приоритет
S (настройка сбора) · **P1**; сам мониторинг — 30 мин/нед, регулярно.

---

## 8. Сводный план по приоритетам

### P0 — «убрать блокеры конверсии» (дни 1–14)
1. Корневой EN README + бейджи + скриншоты + quickstart (§1) — L
2. Description / topics / website / social preview (§2) — S
3. Опубликовать стабильный `3.2.0` + навести порядок с веткой (§3) — M

### P1 — «системный рост» (недели 2–6)
4. Comparison-таблица в README + первая Habr-статья-сравнение (§5) — L
5. Issue/PR-шаблоны + CONTRIBUTING + CoC + labels + 4–6 good first issue (§4) — M
6. CHANGELOG.md задним числом (§3) — M
7. PR в awesome-листы + GIF онбординга (§6) — S+S
8. Настроить метрики (§7) — S

### P2 — «масштабирование» (месяцы 2–3)
9. GitHub Pages лендинг + Comparison-страница (§5) — L
10. dev.to + Reddit-серия + Show HN (§5, §6) — L
11. Telegram-канал проекта + мониторинг сообществ (§5, §6) — M
12. FUNDING / CODEOWNERS, авто-релиз из CI (§3, §4) — M

### Что даст максимальный эффект на единицу усилий (top-5)
1. Корневой EN README со скриншотами (P0) — снимает главный блокер.
2. Стабильный релиз 3.2.0 + ветки (P0) — доверие + триггер для постов.
3. Metadata: topics + social preview (P0, 30 мин) — мгновенная видимость в поиске.
4. Comparison-статья/таблица (P1) — дифференциация против mtg/telemt/teleproxy.
5. good first issue + awesome-листы (P1) — дешёвый долгосрочный приток.

---

## Приложение A. Готовые тексты (copy-paste)

**Description (Settings):**
> Web-first Telegram MTProto→WebSocket proxy for .NET: web panel, multi-token ACL, built-in WEB browser-relay, native Bot API gateway, Prometheus/OpenTelemetry. Docker-ready.

**Topics:** `telegram`, `telegram-proxy`, `mtproto`, `mtproto-proxy`, `websocket`, `proxy`, `dotnet`, `csharp`, `aspnet-core`, `self-hosted`, `docker`, `bot-api`, `opentelemetry`, `prometheus`, `censorship-circumvention`, `homelab`, `obfuscation`

**README one-liner (позиционирование, §0):**
> tg-ws-proxy-csharp is a web-first Telegram proxy appliance for .NET: local MTProto→WebSocket proxy + built-in WEB browser-relay + native Bot API gateway — managed from a web panel, deployable as a single container, with Prometheus / health / OpenTelemetry out of the box. For self-hosted teams and the .NET stack.

**Сравнительная таблица (каркас, в README):**

| Возможность | tg-ws-proxy-csharp | mtg | telemt | teleproxy | tproxy-relay |
|---|---|---|---|---|---|
| Web-панель / REST API | ✅ | ❌ | ❌ | ❌ | admin API |
| Multi-token + ACL + rate-limit | ✅ | ❌ (1 секрет) | ❌ | до 16, без ACL | SQLite-ключи |
| Bot API gateway (нативный MTProto) | ✅ | ❌ | ❌ | ❌ | ❌ |
| WEB-proxy без nginx+MTProxy | ✅ | ❌ | черновик | ❌ | ❌ (нужен nginx+MTProxy) |
| Prometheus + health + OTel | ✅ | Prometheus | ❌ | Prometheus | Prometheus/healthz |
| Язык/рантайм | C#/.NET 11 | Go | Rust | C | C# |

> Таблицу держать честной и сверять с актуальным состоянием конкурентов (срез t1, 2026-11-28); она же — источник для Habr/dev.to-сравнений.
