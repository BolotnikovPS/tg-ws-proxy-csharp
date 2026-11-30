# Конкурентный анализ: MTProto-прокси для Telegram (GitHub)

> Исполнитель: researcher (t1, competitor-analysis). Дата среза: 2026-11-28.
> Источники: GitHub REST API / shields.io-бейджи / releases.atom / commits.atom / README файлы (все цифры — live-срез на дату выше; где данных нет, стоит «н/д»).

## 1. Резюме

1. **Апстрим Flowseal/tg-ws-proxy — гиперпопулярен и очень активен**: 11.6k★ / 686 fork / 283 открытых issue, MIT, создан 2026-03-04; релизы каждые 1–3 недели (8 релизов за 19.09–23.11.2026); у одного релиза v1.12.0 суммарно ≈141 тыс. скачиваний бинарников. Это потребительское настольное приложение (tray) на Python (PyInstaller-сборки .exe/.dmg/.deb/.rpm), а не серверный продукт.
2. **Серверные MTProto-прокси** — отдельная, плотно занятая ниша: mtg (Go, 3.7k★), telemt (Rust, 5.8k★, еженедельные релизы), teleproxy (C, 365★), mtproto.zig (Zig, 2.0k★), mtprotoproxy (Python, 2.2k★, затухает), seriyps/mtproto_proxy (Erlang, 799★), официальный MTProxy (C, 7k★, без лицензии, фактически заморожен).
3. **C#-ниша пустая**: по GitHub-поиску `telegram mtproto proxy language:C#` всего 6 репозиториев, все с 0–94★: две реинкарнации Flowseal (ilchenkoevgeny/TgWsProxyNet 0★ — Windows Service; Sunsunflower-deb/tgws-one 3★ — WPF+MSI+zapret), независимый WEB-relay (yourO2xygen/tproxy-relay 2★), панель с встроенным MTProto→WS (ZapretYoutubeDiscordPanel 3★), читалка данных Telemt (0★) и мёртвый с 2018 TGMTProto/MTProtoProxy (94★). Наш `tg-ws-proxy-csharp` (2★ / 1 fork) — самый функционально насыщенный C#-вариант, но практически без тракции.
4. **Прямых аналогов трём нашим дифференциаторам почти нет**: WEB-proxy (browser-relay) есть только у tproxy-relay (2★, требует nginx+certbot+отдельный MTProxy) и «черновик» у telemt; Bot API gateway (нативный MTProto) не делает никто; web-панель + hot-reload конфига + per-token/per-IP статистика + OpenTelemetry отсутствуют у всех конкурентов.
5. **Главный риск** — не функционал, а **позиционирование и видимость**: у нас нет EN-доков, ни одного скриншота/бейджа в README, работа ведётся на не-default ветке `new/3.2.0` (default `main` = 3.1.0), нет стабильного релиза (только beta1…beta9).

## 2. Методика

- GitHub REST API `/repos/{repo}` — звёзды/форки/язык/лицензия/даты.
- `releases.atom` / `commits.atom` — каденция релизов и коммитов (последние 20 коммитов, окно дат).
- shields.io-бейджи (`/github/{stars,forks,issues,last-commit,license}/:repo.json`) — кросс-проверка без API-лимитов.
- README (raw) — оценка качества доков (языки, скриншоты, quickstart, структура).
- Локальный репозиторий — собственный срез (`git`, `docs/`, `.github/`).

Ограничение: GitHub API rate-limit исчерпан в середине исследования, часть метрик взята из бейджей/atom-фидов (значения консистентны с REST, но open-issues в бейджах исключают PR — отмечено «open issues (без PR)»).

Оценка открытых PR (разница «API open_issues» − «shields open issues»): Flowseal ≈6, mtg ≈9, telemt ≈15, TelegramMessenger/MTProxy ≈37, mtprotoproxy ≈7, seriyps ≈1, остальные 0. То есть живой PR-трафик есть у Flowseal/mtg/telemt, у официального MTProxy — в основном «висящие» issue.

## 3. Карта ландшафта

Три сегмента:

- **A. Потребительские локальные «ускорители»** (WS→DC, tray/GUI): Flowseal/tg-ws-proxy (Python) и его C#-порты (наш проект, TgWsProxyNet, tgws-one). Решают «Telegram медленно/заблокирован на моём устройстве», ставятся локально на 127.0.0.1:1443.
- **B. Серверные MTProto-прокси** (FakeTLS/SNI, adtag, DPI-обход): mtg, telemt, teleproxy, mtproto.zig, mtprotoproxy, seriyps, официальный MTProxy. Ставятся на VPS, раздают ссылки `tg://proxy`, маскируются под HTTPS.
- **C. WEB-proxy (browser-relay) релеи** для Telegram Desktop тип «WEB»: tproxy-relay (C#), telemt (в разработке), наш встроенный WEB-proxy bridge.

Наш проект пересекает A и C (и добавляет Bot API gateway), что даёт уникальность, но и размывает месседж — см. §8.

## 4. Сравнительная таблица

| Проект | ★ / forks | Язык / лицензия | Архитектура (FakeTLS / транспорты / fallback) | Доки (EN/RU, скриншоты, quickstart) | CI/CD | Релизы / активность | Community (open issues) |
|---|---|---|---|---|---|---|---|
| **Flowseal/tg-ws-proxy** (upstream) | 11.6k / 686 | Python / MIT | WS→`kws*.web.telegram.org` + CF-proxy + CF Worker + H2 media + TCP fallback; FakeTLS `ee` с зеркалированием key share, профилированием сайта-маскировки и replay-защитой; 301-редирект для HTTP | RU + EN-зеркало, 3 скриншота (preview dark/light + 1MB workflow.png), постраничный quickstart на 3 ОС + Docker, CF/CF Worker/FakeTLS-nginx гайды, автобот разбора issue-логов | build.yml (PyInstaller-матрица ОС, авторелизы от github-actions) + issue-triage.yml | 8 релизов за 2 мес; ~20 коммитов/17 дн; очень активен | 283 (без PR) |
| **9seconds/mtg** | 3.7k / 393 | Go / MIT | Classic + secure `dd` + FakeTLS `ee`; domain fronting (byte-identical отдача реального сайта), doppelganger (эмуляция TLS-статистики), SOCKS5-chaining, PROXY protocol v1/v2, blocklist; **без WebUI, один секрет, без adtag (v2)** | EN (исчерпывающий, rationale + BEST_PRACTICES + example.config.toml как референс + `mtg doctor` + таблица метрик); без скриншотов; RU только в issue-комментариях | CI + codecov (бейджи в README) | v2.3.0 (03.11.2026); burst-релизы (март–апрель, затем ноябрь); ~20 коммитов/28 дн | 17 (без PR) |
| **telemt/telemt** | 5.8k / 282 | Rust (Tokio) / лицензия не распознана GitHub (NOASSERTION) | Classic + secure `dd` + FakeTLS `ee` + SNI fronting (заявлена «почти behaviourally consistent» TLS-эмуляция); replay-защита; masking-перенаправление на реальный сайт; middle-end pool; IPv6/fast mode; **WEB-реализация (WebView datachannel) в черновике с 22.08.2026** | EN + RU README, install.sh одной командой, FAQ EN/RU, Architecture/Config-параметры/OpenBSD, схема | CI (бейдж releases/stars) | еженедельные релизы 3.5.10→3.5.17 (03.10–12.11.2026); ~20 коммитов/8 дн; очень активен | 26 (без PR) |
| **teleproxy/teleproxy** | 365 / 18 | C / GPLv2 (бейдж в README; LICENSE-файл по API не найден) | Fake-TLS-камуфляж, direct-to-DC (без middle-end), Dynamic Record Sizing, Prometheus, до 16 секретов с лейблами и per-secret лимитами; 8MB Docker-образ; E2E-тесты против реального Telegram | EN, 7 изображений, бейджи (CI/Docker/stars/release/TG), docs-сайт teleproxy.github.io + страница **Comparison** + one-click Deploy, Telegram-канал | test.yml (CI-бейдж) | релизы до v4.16.1 (01.08.2026); последний коммит 13.10.2026 | 3 (без PR) |
| **sleep3r/mtproto.zig** | 2.0k / 70 | Zig / MIT | «прячется в обычном HTTPS» (TLS 1.3-маскировка); 177KB бинарь, <1MB RAM, 0 зависимостей | README 48.7KB, **4 языка (EN/RU/ZH/FA)**, 5 изображений, бейджи, one-command setup | н/д (бейджей CI нет) | релизы до v1.15.4 (30.09.2026); последний коммит 01.10.2026 — затухает | 1 (без PR) |
| **alexbers/mtprotoproxy** | 2.2k / 518 | Python / MIT | async, classic + `dd` + FakeTLS, adtag, несколько инстансов с балансировкой, uvloop, Prometheus; ~4k одновременных пользователей/1 CPU | EN, короткий 4-шаговый quickstart + GIF-демо + wiki (без Docker / оптимизация) | признаков CI в README нет | v1.1.2 (16.03.2026), до этого пауза с 2022; последний коммит 31.05.2026 — затухает | 105 (без PR) |
| **seriyps/mtproto_proxy** | 799 / 133 | Erlang / Apache-2.0 | adtag, `dd`, Fake-TLS, secure-only (`allowed_protocols`), split-mode + SNI-secrets (0.8.4); питает @socksy_bot | EN, 43 заголовка, без скриншотов, warning о приватности, TG-чат поддержки | мигрировал на GitHub Actions (в changelog) | 0.8.4 (11.04.2026); последний коммит 14.04.2026 — затухает | 48 (без PR) |
| **TelegramMessenger/MTProxy** (официальный) | 7.0k / 1.1k | C / **без лицензии** | эталонный: adtag, proxy-secret + proxy-multi.conf, stats :8888; FakeTLS через секреты `ee` | EN, 3.5KB — только build/run | н/д | единственный релиз v1 (2018); ~20 коммитов/379 дн — эпизодические | 304 (без PR) |
| **yourO2xygen/tproxy-relay** (C# WEB-relay) | 2 / 0 | C# (.NET 10) / MIT | **WEB-proxy (browser-relay)** по протоколу tproxy-server: 4 несущие (https long-poll / websocket / https-lanes / websocket-lanes), HMAC-capability bridge-страница, SQLite-реестр ключей, Admin API + Telegram-бот, сайт-прикрытие, Prometheus/healthz; **требует nginx+certbot+отдельный MTProxy-контейнер** | RU + EN (README_EN), бейджи (ci/release/license), ASCII-схема, пошаговая установка, таблица диагностики, docs/PROTOCOL.md, CHANGELOG | ci.yml (обе ветки) | релизы есть (бейдж release); последний коммит 23.09.2026 | 0 |
| **ilchenkoevgeny/TgWsProxyNet** (C# порт) | 0 / 0 | C# (.NET 10) / MIT | Windows Service, локальный MTProto→WS, «вдохновлён Flowseal» | минимальный | н/д | активен (коммит ~25.11.2026) | 0 |
| **Sunsunflower-deb/tgws-one** (C#) | 3 / 0 | C# / MIT | TG WS Proxy + zapret в одном WPF-приложении, MSI-инсталлятор | минимальный | н/д | активен (коммит ~27.11.2026) | 0 |
| **TGMTProto/MTProtoProxy** (C# 2018) | 94 / 23 | C# / MIT | ранняя реализация MTProto-прокси | минимальный | нет | мёртв с 2018 | 14 |
| **tg-ws-proxy-csharp** (наш) | 2 / 1 | C# / **.NET 11** / MIT | порт Flowseal до v1.12.0: WS-pool + CF-proxy + CF Worker + H2 media + TCP fallback + FakeTLS `ee` (зеркалирование key share, профилирование, replay); **web-only ASP.NET Core хост**, web-панель, multi-token+ACL+limits+rate-limit, PROXY protocol v1, Prometheus+health+Swagger, OpenTelemetry, **WEB-proxy bridge (https long-poll / websocket)**, **Bot API gateway (нативный MTProto)** | 12 доков, ~137KB, **только RU, 0 скриншотов/бейджей**; README лежит в docs/README.md (GitHub подхватывает как fallback) | один workflow: test (.NET 11) + multi-arch Docker push (amd64/arm64) в Docker Hub; **только на ветке `main` и тегах** | релизы только **beta1…beta9** (31.10–27.11.2026); ~20 коммитов/21 дн на ветке `new/3.2.0`; default `main` = 3.1.0 | 0 |

## 5. Профили ключевых конкурентов

### 5.1 Flowseal/tg-ws-proxy (upstream, Python)
- **Что это**: локальный MTProto-прокси «частичного обхода замедления Telegram», трафик идёт через WS на домены `kws*.web.telegram.org`, с каскадом fallback CF-worker → CF-proxy → TCP; FakeTLS `ee`-секрет для маскировки под HTTPS-сайт.
- **Почему взлетел**: решает массовую боль (замедление Telegram в РФ), ставится двойным кликом, есть tray-GUI и автонастройка `tg://proxy`; релизы под Windows 7–11 / macOS / Linux (.exe/.dmg/.deb/.rpm).
- **Организация проекта** (образцовый growth-движок): issue-шаблоны (bug/feature/config), автобот разбора логов с готовыми ответами, CODEOWNERS, FUNDING, SourceForge-зеркало, RU+EN доки, превью-скриншоты, список контрибьюторов.
- **Слабое место для серверного использования**: один секрет, консольный/tray-режим, нет web-панели/API, наблюдаемость — текстовая строка статистики в лог каждые 60 с (нет Prometheus/traces), Python-рантайм (для десктоп-сборки пакуется PyInstaller).

### 5.2 9seconds/mtg (Go)
- Самый «инженерно зрелый» серверный прокси: точная FakeTLS-эмуляция + doppelganger (имитация статистических характеристик TLS-трафика сайта-прикрытия), byte-identical domain fronting, SOCKS5-chaining, PROXY protocol v1/v2, blocklist, Prometheus/statsd.
- **Принципиальная позиция автора**: «прокси должен быть интимным, без adtag, без WebUI, один секрет» — это освобождает нишу для «многопользовательского управляемого прокси с панелью» (наш профиль).

### 5.3 telemt/telemt (Rust)
- Самый быстрорастущий конкурент (5.8k★ за ~11 мес): заявляет «почти behaviourally consistent» TLS-fronting, middle-end pool, masking на реальный сайт, WEB-реализацию через WebView.
- Тактика роста: one-liner install.sh, FAQ EN/RU, канал в Telegram, крипто-донаты, именованные релизы.

### 5.4 teleproxy/teleproxy (C)
- Новый игрок (создан 2026-03-26, 365★) с сильным growth-набором: отдельный docs-сайт, страница «Comparison» с конкурентами, one-click Deploy (генерит секрет и скрипт), QR-код подключения, до 16 секретов с лейблами, E2E-тесты против реального Telegram, 8MB Docker.
- Лицензия GPLv2 — для нас не проблема (наш порт MIT от Flowseal).

### 5.5 sleep3r/mtproto.zig (Zig)
- Лучший пример **продуктового маркетинга**: «177KB бинарь, <1MB RAM, 0 зависимостей», 4 языка README (EN/RU/ZH/FA), one-command setup + «one link to share».

## 6. Сильные стороны конкурентов (чему у них учиться)

1. **Flowseal**: упаковка и дистрибуция (готовые бинарники на 4 ОС + зеркало + Funding), автобот поддержки, RU+EN доки, скриншоты, высокая частота релизов.
2. **mtg**: глубина anti-DPI (doppelganger, точная FakeTLS), честные метрики, «док-конфиг» как документация, `doctor`-диагностика.
3. **telemt**: темп (еженедельные релизы), EN+RU FAQ, «почему Rust»-обоснование, WEB-амбиция.
4. **teleproxy**: docs-сайт + Comparison-страница + one-click Deploy + QR — эталон онбординга; per-secret лимиты; E2E против реального Telegram.
5. **mtproto.zig**: продуктовый месседж в одну строку + многоязычные README.
6. **tproxy-relay**: единственный конкурент с полноценным WEB-proxy протоколом + Admin API + ботом + CHANGELOG — прямое пересечение с нашим WEB-proxy.

## 7. Слабые места конкурентов (где у них дыры)

1. **Нет управляющего web-слоя**: mtg прямо отказывается от WebUI; telemt/teleproxy/mtproto.zig конфигурируются файлами; официальный — файлами и статами :8888. Ни у кого нет hot-reload конфига, CRUD токенов и дашборда трафика в одном процессе.
2. **Один секрет или слабая модель доступа**: Flowseal/mtg — один секрет; teleproxy — до 16 секретов, но без ACL/rate-limit по IP и без панели; официальный — proxy-multi.conf.
3. **Слабая наблюдаемость**: только метрики (Prometheus/statsd) у mtg/teleproxy/mtprotoproxy; нет traces (OTel), нет per-token/per-IP статистики, нет health-статусов наружу (кроме tproxy-relay).
4. **WEB-proxy почти ниша не занята**: tproxy-relay требует nginx+certbot+отдельный MTProxy; telemt — только черновик через WebView. Встроенного «MTProto→DC + WEB-bridge в одном бинарнике» нет ни у кого.
5. **Bot API gateway отсутствует у всех** — это полностью пустое пространство.
6. **C#/.NET отсутствует как класс**: .NET-компании вынуждены брать Go/Rust/Python/Erlang.
7. **Затухающие проекты** создают «вакансию»: mtprotoproxy (май 2026), seriyps (апр 2026), mtproto.zig (окт 2026), официальный MTProxy (без лицензии и релизов) — их пользователи ищут поддерживаемую альтернативу.

## 8. Белые пятна и возможности дифференциации C#-порта

Приоритет (P0 = делать первым):

- **P0 — «web-first MTProto/WEB-прокси-аппарат»** (web-only + Docker + observability в одном флаконе). Ни один серверный конкурент не даёт панель + REST API + hot-reload + Prometheus + health + OTel + multi-token + ACL/limits в одном контейнере. Это и есть отстройка от mtg/telemt/teleproxy («файл-конфиг»).
- **P0 — встроенный WEB-proxy (browser-relay) без внешней инфраструктуры**. В отличие от tproxy-relay (nginx+certbot+отдельный MTProxy), у нас WEB-bridge живёт в том же процессе, что и MTProto→WS, и ходит в DC сам. Позиционировать как «WEB-proxy за один контейнер + один PFX-сертификат».
- **P0 — Bot API gateway (нативный MTProto)**. Уникально: локальный Bot API-сервер для TBotPlatform без `api.telegram.org`. Аудитория — self-hosted боты и .NET-разработчики; в цензурируемых средах снимает зависимость от API-домена.
- **P1 — .NET/C# как класс**. Позиция «MTProto-прокси для .NET-стека: Kestrel, IIS/Windows Service, Azure, systemd, Docker» — единственный живой C#-вариант; нишевый, но без конкуренции.
- **P1 — управляемый многопользовательский режим** (multi-token + ACL + rate-limit + per-token/per-IP статистика). Закрывает дыру «один секрет у всех» у Flowseal/mtg и «16 секретов без ACL» у teleproxy.
- **P2 — anti-DPI глубина**. Сейчас наш FakeTLS паритетен upstream (зеркалирование key share, профилирование, replay-защита), но mtg (doppelganger) и telemt (behaviourally-consistent TLS) глубже. Ориентир на следующую итерацию: статистическая эмуляция трафика сайта-прикрытия + DRS (у teleproxy) + повторные пробы против реального DPI.
- **P2 — продуктовый слой**, которого нет у нас: EN-доки, скриншоты панели/метрик, бейджи (CI/stars/license/release), one-line Docker quickstart, Comparison-страница в духе teleproxy, QR/link-генерация уже есть в панели — показать её.

### Что НЕ делать (красные линии)
- Не соревноваться с Flowseal за десктоп-потребителя (tray/автообновление/Windows 7) — там апстрим доминирует и уже есть 2 C#-клона (TgWsProxyNet, tgws-one).
- Не копировать «просто серверный MTProto-прокси» mtg/telemt — рынок занят и быстрее нас.
- Не дублировать документацию в двух языках вручную до тех пор, пока RU-доки не стабилизируются — сначала RU + EN README-лендинг.

## 9. Выводы о позиционировании

Рекомендуемая формулировка позиционирования:

> **tg-ws-proxy-csharp — web-first «аппарат» для Telegram: локальный MTProto→WebSocket прокси + встроенный WEB-proxy (browser-relay) + Bot API gateway, управляемый из веб-панели, разворачиваемый одним контейнером, с Prometheus/health/OpenTelemetry из коробки — для self-hosted команд и .NET-стека.**

Три опорных дифференциатора (в порядке убывания «пустоты ниши»): **Bot API gateway (никто не делает) → WEB-proxy без внешней инфраструктуры (один конкурент 2★) → web-панель + observability + multi-token (никто в серверном сегменте)**.

Ближайшие действия для конверсии функционала в тракцию (передаётся в стратегию продвижения):
1. Стабильный релиз (выйти из `beta`), переключить default-ветку на актуальную или мержить в `main` регулярно, чтобы GitHub-страница и CI отражали живое состояние.
2. README-лендинг: EN-версия, 2–3 скриншота (панель, метрики, ссылки), бейджи, one-line Docker quickstart.
3. Comparison-страница «tg-ws-proxy-csharp vs mtg / telemt / teleproxy / tproxy-relay» (приём teleproxy) + короткий видео-гиф онбординга.
4. Сфокусированные анонсы в целевых сообществах: .NET/C# (dotnet, r/csharp), self-hosted (r/selfhosted, homelab), Telegram-чаты по обходу блокировок — с упором на уникальные фичи, а не на «ещё один прокси».

## 10. Ссылки (проверено 2026-11-28)

- Upstream: [Flowseal/tg-ws-proxy](https://github.com/Flowseal/tg-ws-proxy) · [релиз v1.12.0](https://github.com/Flowseal/tg-ws-proxy/releases/tag/v1.12.0) · [docs/README.md](https://github.com/Flowseal/tg-ws-proxy/blob/main/docs/README.md)
- Наш проект: [BolotnikovPS/tg-ws-proxy-csharp](https://github.com/BolotnikovPS/tg-ws-proxy-csharp)
- [9seconds/mtg](https://github.com/9seconds/mtg) · [v2.3.0](https://github.com/9seconds/mtg/releases/tag/v2.3.0) · [BEST_PRACTICES.md](https://github.com/9seconds/mtg/blob/master/BEST_PRACTICES.md)
- [telemt/telemt](https://github.com/telemt/telemt) · [README.ru.md](https://github.com/telemt/telemt/blob/main/README.ru.md)
- [teleproxy/teleproxy](https://github.com/teleproxy/teleproxy) · [docs-сайт](https://teleproxy.github.io) · [Comparison](https://teleproxy.github.io/comparison/)
- [sleep3r/mtproto.zig](https://github.com/sleep3r/mtproto.zig) · [alexbers/mtprotoproxy](https://github.com/alexbers/mtprotoproxy)
- [seriyps/mtproto_proxy](https://github.com/seriyps/mtproto_proxy) · [TelegramMessenger/MTProxy](https://github.com/TelegramMessenger/MTProxy)
- C#-аналоги: [yourO2xygen/tproxy-relay](https://github.com/yourO2xygen/tproxy-relay) · [ilchenkoevgeny/TgWsProxyNet](https://github.com/ilchenkoevgeny/TgWsProxyNet) · [Sunsunflower-deb/tgws-one](https://github.com/Sunsunflower-deb/tgws-one) · [TGMTProto/MTProtoProxy](https://github.com/TGMTProto/MTProtoProxy)
- Протокол WEB-proxy: [telegramdesktop/tproxy-server](https://github.com/telegramdesktop/tproxy-server)

