# Исследование: улучшение, развитие и продвижение tg-ws-proxy-csharp

> Сводный документ. Дата среза: 2026-11-28. Источники — три отчёта команды AgentTeams:
> - [competitor-analysis.md](competitor-analysis.md) — t1, конкурентный анализ 13 GitHub-проектов;
> - [repository-audit-roadmap.md](repository-audit-roadmap.md) — t2, аудит репозитория + роадмап;
> - [promotion-strategy.md](promotion-strategy.md) — t3, стратегия продвижения.

---

## 1. Диагноз (главный вывод)

**Проблема не в коде, а в видимости.** Инженерная база сильная: ~63 тыс. строк C#, Clean-слойка
(Domain/Application/Infrastructure/Host), ~660 тестов, BenchmarkDotNet, Prometheus + OpenTelemetry +
health + Swagger, multi-token + ACL + rate-limit, встроенный WEB-proxy bridge и уникальный Bot API gateway,
production-grade multi-arch non-root Docker. Но снаружи этого не видно:

- корневого `README.md` нет (только `docs/README.md`, RU-only, 0 скриншотов/бейджей);
- работа идёт на не-default ветке `new/3.2.0`, а `main` (= 3.1.0) отстаёт → CI триггерится только на `main` и фактически спит;
- релизы только `beta1…beta9`, стабильного нет; нет CHANGELOG/CONTRIBUTING/SECURITY/CODEOWNERS;
- нет description/topics/social preview, EN-доков, .NET-анализаторы отключены (`EnableNETAnalyzers=false`).

## 2. Позиционирование

> **tg-ws-proxy-csharp — web-first «аппарат» для Telegram: локальный MTProto→WebSocket прокси +
> встроенный WEB-proxy (browser-relay) + Bot API gateway, управляемый из веб-панели, разворачиваемый
> одним контейнером, с Prometheus/health/OpenTelemetry из коробки — для self-hosted команд и .NET-стека.**

Три дифференциатора по убыванию «пустоты ниши»:
1. **Bot API gateway на нативном MTProto** — не делает никто;
2. **WEB-proxy без внешней инфраструктуры** — единственный конкурент (tproxy-relay, 2★) требует nginx+certbot+отдельный MTProxy;
3. **web-панель + observability + multi-token/ACL** — ни у кого в серверном сегменте.

## 3. Консолидированный план (P0 → P1 → P2)

| Приоритет | Действие | Эффект | Трудоёмкость |
|---|---|---|---|
| **P0** (дни 1–14) | Корневой EN `README.md`: питч + бейджи + 2–3 скриншота + one-line `docker run` + сравнит. таблица | Снимает главный блокер конверсии | L |
| **P0** | Metadata: description + topics + website + social preview 1280×640 | Мгновенная видимость в GitHub-поиске | S |
| **P0** | Стабильный релиз `3.2.0` + навести порядок с веткой (`new/3.2.0`→`main`) | Доверие, живой CI/Docker, триггер для постов | M |
| **P1** (нед. 2–6) | CI на `main`+`new/**`: build/test + `dotnet format --verify` + покрытие + бейдж | Честная проверка реальной разработки | M |
| **P1** | CHANGELOG.md + release-воркфлоу (Conventional Commits уже есть) + ghcr-зеркало | Соцдоказательство, авторелизы | M |
| **P1** | CONTRIBUTING/SECURITY/CODEOWNERS + issue/PR-шаблоны + labels + 4–6 «good first issue» | Превращение зрителей в контрибьюторов | S–M |
| **P1** | Dependabot + единый источник версии + включить .NET-анализаторы | Против затухания из-за устаревших зависимостей | S–L |
| **P1** | Comparison-страница + первая Habr-статья-сравнение | Дифференциация против mtg/telemt/teleproxy | L |
| **P1** | PR в awesome-листы + GIF онбординга + настроить метрики (Traffic/Docker pulls) | Дешёвый долгосрочный приток | S |
| **P2** (мес. 2–3) | GitHub Pages лендинг + dev.to/Reddit + Show HN + Telegram-канал | Масштабирование трафика | L |
| **P2** | NuGet-пакет ядра (Bot API gateway / прокси-сборки) | Выход в пустую .NET-нишу | L |
| **P2** | Anti-DPI глубина (doppelganger/DRS по образцу mtg/teleproxy) | Паритет по обходу DPI | L |
| **P2** | Мелочи: `EXPOSE 8081`→`80`, `.qwen/` в `.gitignore`, убрать `\r` на стр. 390, расширить `docs/build.md` | Гигиена | S |

## 4. Роадмап развития фич (4 этапа)

1. **Конверсия (0–2 нед.)** — упаковать написанное: EN-лендинг, стабильный релиз, живой CI/ветка.
2. **Доводка уникальных фич (2–6 нед.)** — Bot API gateway (закрыть план 10.5, e2e-смоук, EN-док) и WEB-proxy bridge (закрепить «один контейнер + один PFX»).
3. **Пакетирование для .NET (1–2 мес.)** — NuGet-пакет ядра.
4. **Глубина (2+ мес.)** — anti-DPI, Comparison-сайт, видео-онбординг, EN-зеркало доков.

## 5. SMART-цели (при выполнении P0 за 2 недели)

| Метрика | 30 дн | 90 дн | 180 дн |
|---|---|---|---|
| Звёзды (от 2★) | 20 | 100 | 300 |
| Docker pulls | ≥50/нед | ≥150/нед | ≥400/нед |
| Внешние контрибьюторы | 0–1 | ≥3 | ≥6 |
| Стабильные релизы | 1 | +2 | +5 |

## 6. Top-5 по «эффект / усилие»

1. Корневой EN README со скриншотами (P0);
2. Стабильный релиз 3.2.0 + ветки (P0);
3. Metadata: topics + social preview (P0, 30 мин);
4. Comparison-статья/таблица (P1);
5. «good first issue» + awesome-листы (P1).

## 7. Красные линии (что НЕ делать)

- Не соревноваться с Flowseal за десктоп-потребителя (tray/автообновление).
- Не клонировать «просто серверный MTProto» mtg/telemt.
- Не переводить всю документацию вручную до стабилизации RU (сначала EN-лендинг).
- Не покупать/накручивать звёзды и не спамить Reddit/TG одним линком.
