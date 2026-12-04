# MeteoAgregat

MeteoAgregat – вебсервіс прогнозування погоди шляхом агрегації даних онлайн-гідрометцентрів, розроблений у межах курсової роботи.

Вебсервіс здійснює отримання, нормалізацію та агрегацію метеорологічних даних із чотирьох джерел: Open-Meteo, OpenWeather, MET Norway та WeatherAPI.com. Формування консенсусного прогнозу передбачає застосування медіанної агрегації числових метеорологічних показників. Для оптимізації швидкодії використовується механізм проміжного зберігання сформованих прогнозів у базі даних.

Основні функціональні можливості:

- отримання прогнозу погоди на п’ять календарних днів;
- пошук населених пунктів та визначення місцеперебування користувача за його згодою;
- перегляд основних і детальних метеорологічних показників;
- відображення інформації про актуальність прогнозу, доступність метеорологічних джерел та відсутність окремих показників;
- збереження локальної історії переглядів;
- реєстрація, автентифікація, відновлення пароля та управління обліковим записом;
- збереження обраних локацій і персональних налаштувань.

Користувацький інтерфейс реалізовано українською мовою. Прогнозні та модельні дані не є фактичними метеорологічними спостереженнями.

## Технології та структура

.NET 10 / ASP.NET Core, EF Core / SQL Server, Identity, React / TypeScript / Vite / vanilla-extract. Серверна частина забезпечує обробку API-запитів та надання клієнтських ресурсів.

| Каталог | Призначення |
|---|---|
| `src/MeteoAgregat.Core` | Контракти, моделі та алгоритми агрегації |
| `src/MeteoAgregat.Infrastructure` | Адаптери метеорологічних джерел, взаємодія з БД, кешування, Identity та SMTP |
| `src/MeteoAgregat.Web` | API, конфігурація, компоненти обробки HTTP-запитів і клієнтська частина |
| `src/MeteoAgregat.Web/ClientApp` | TSX/CSS.ts, конфігурація npm і клієнтські тести |
| `tests/MeteoAgregat.UnitTests` | Модульні тести |
| `tests/MeteoAgregat.IntegrationTests` | Інтеграційні та браузерні тести, допоміжні компоненти |

`MeteoAgregat.sln` містить п’ять .NET-проєктів; міграції EF і файли фіксації версій NuGet/npm зберігаються в репозиторії.

## Передумови

- Windows, .NET SDK **10.0.403** або оновлення 10.0.4xx, дозволене `global.json`.
- Node.js **24.13.1** / npm **11.8.0** – рекомендовані версії. Vite вимагає Node `^20.19.0 || >=22.12.0`.
- SQL Server 2022 Express/Developer, рівень сумісності 160. Приклади використовують власний `SQLEXPRESS` з автентифікацією Windows.
- PowerShell; для роботи в IDE – Visual Studio 2026 із засобами ASP.NET. Для браузерних тестів – Microsoft Edge або налаштований канал Chromium у Playwright.

## Відновлення та збирання

Наведені команди PowerShell необхідно виконувати з кореневого каталогу репозиторію:

```powershell
dotnet tool restore
dotnet restore MeteoAgregat.sln --locked-mode
dotnet build MeteoAgregat.sln --configuration Release --no-restore -m:1 -nr:false
```

Web-проєкт автоматично виконує `npm ci --no-fund --no-audit` і `npm run build`. Окремий сервер Vite не потрібний.

## Приватна конфігурація та база даних

Облікові дані зберігати в User Secrets під час розробки або захищених змінних середовища на сервері, не в Git. У Visual Studio: Web → Manage User Secrets. У назвах змінних середовища `__` замінює `:`; вони переважають User Secrets.

### Базовий запуск

Потрібні SQL Server, HTTPS і Data Protection. Приклад налаштування **власної локальної БД** без SQL-пароля:

```powershell
dotnet user-secrets set 'ConnectionStrings:MeteoAgregat' 'Server=.\SQLEXPRESS;Database=MeteoAgregat;Integrated Security=True;Encrypt=True;TrustServerCertificate=True;Connect Timeout=5' --project src/MeteoAgregat.Web
dotnet ef database update --project src/MeteoAgregat.Infrastructure --startup-project src/MeteoAgregat.Web --configuration Release --no-build
```

Перевірити цільову БД: для нової потрібні права створення, для наявної – застосування п’яти міграцій. Запуск не застосовує міграції автоматично; фабрика контексту БД використовує налаштування User Secrets та змінні середовища. `TrustServerCertificate=True` призначений для локального SQL; на сервері потрібна перевірка TLS-сертифіката.

Data Protection на Windows захищає ключі через DPAPI CurrentUser. `DataProtection__KeyDirectory`, якщо заданий, має вказувати на постійний приватний каталог **поза репозиторієм**, доступний обліковому запису застосунку. Не публікувати й не видаляти діюче сховище ключів. Інші ОС потребують налаштованого сертифіката та належних прав доступу.

### Усі чотири погодні джерела

Open-Meteo не потребує ключа. Для роботи інших метеорологічних джерел необхідно задати відповідні параметри в User Secrets:

```json
{
  "WeatherProviders:OpenWeather:ApiKey": "<власний ключ>",
  "WeatherProviders:WeatherApi:ApiKey": "<власний ключ>",
  "WeatherProviders:MetNorway:UserAgent": "<назва/версія застосунку та реальний контактний email або HTTPS URL>"
}
```

Недоступні дані не підміняються тестовими. Для WeatherAPI.com за замовчуванням установлено три місцеві календарні дати; `WeatherProviders:WeatherApi:ForecastDays` має відповідати тарифу.

### Листи відновлення пароля

SMTP за замовчуванням вимкнено. Для надсилання листів налаштувати власний SMTP-сервер, замінивши заповнювачі:

```json
{
  "Email:Enabled": true,
  "Email:Host": "<SMTP hostname>",
  "Email:Sender": "<дозволена адреса відправника>",
  "Email:Username": "<SMTP username>",
  "Email:Password": "<SMTP app password>",
  "Email:Port": 587,
  "Email:TlsMode": "StartTls",
  "Email:UseAuthentication": true
}
```

`Accounts:ResetOrigin` має відповідати базовій HTTPS-адресі вебсервісу з урахуванням порту; локальне значення – `https://localhost:7243`.

## Локальний запуск

```powershell
dotnet dev-certs https --trust
dotnet run --project src/MeteoAgregat.Web --configuration Release --no-build --launch-profile https
```

Відкрити `https://localhost:7243/`. `/health/live` перевіряє процес, `/health/ready` – БД і міграції, але не погодні API. Геолокація потребує HTTPS та дозволу користувача.

## Постійні тести

Набір: **409 модульних + 387 інтеграційних без браузера + 209 браузерних + 49 клієнтських = 1054 випадки**.

Команди тестування рекомендовано виконувати в окремому сеансі PowerShell, щоб тестові змінні середовища не впливали на звичайний запуск програми.

Після Release-збірки виконати категорії послідовно:

```powershell
$run = Join-Path '.local/test-results' ([guid]::NewGuid().ToString('N'))
dotnet test tests/MeteoAgregat.UnitTests/MeteoAgregat.UnitTests.csproj -c Release --no-build --no-restore --logger trx --results-directory "$run/unit"

$env:METEO_TEST_SQL_CONNECTION_STRING = 'Server=.\SQLEXPRESS;Database=master;Integrated Security=True;Encrypt=True;TrustServerCertificate=True;Connect Timeout=5'
$env:DataProtection__KeyDirectory = Join-Path $env:TEMP ('MeteoAgregat_TestKeys_' + [guid]::NewGuid().ToString('N'))
dotnet test tests/MeteoAgregat.IntegrationTests/MeteoAgregat.IntegrationTests.csproj -c Release --no-build --no-restore --filter 'FullyQualifiedName!~MeteoAgregat.IntegrationTests.Browser.' --logger trx --results-directory "$run/integration"

$env:METEO_RUN_BROWSER_TESTS = '1'
$env:METEO_BROWSER_CHANNEL = 'msedge'
$env:METEO_BROWSER_SCREENSHOT_DIRECTORY = Join-Path (Get-Location) "$run/screenshots"
dotnet test tests/MeteoAgregat.IntegrationTests/MeteoAgregat.IntegrationTests.csproj -c Release --no-build --no-restore --filter 'FullyQualifiedName~MeteoAgregat.IntegrationTests.Browser.' --logger trx --results-directory "$run/browser"

npm test --prefix src/MeteoAgregat.Web/ClientApp
```

Тестова інфраструктура створює окремі тестові бази даних з унікальними ідентифікаторами, застосовує міграції та видаляє їх після завершення перевірок; тестовий обліковий запис потребує відповідних прав. **Не використовувати робочу БД.** Зовнішні погодні, геокодувальні та поштові залежності контрольовані; реальні API-ключі й SMTP не потрібні.

Без необхідних змінних середовища відповідні тести пропускаються. SQL/браузерні перевірки виконувати послідовно, із запасом оперативної пам’яті; за потреби – по класах, змінивши `--filter`. Для кожного запуску тестів задавати окремі каталоги результатів і знімків екрана.

Для звичайних тестів змінні `METEO_CLIENT_COVERAGE_DIR`, `METEO_CLIENT_COVERAGE_RUN_DIR`, `METEO_NODE_COVERAGE_RUN_DIR` мають бути відсутні.

У Visual Studio змінні середовища задати **до запуску IDE**. Перед виконанням клієнтських тестів необхідно зібрати клієнтську частину: вони читають згенеровані CSS/HTML.

## Формування збірки для розгортання

```powershell
dotnet publish src/MeteoAgregat.Web/MeteoAgregat.Web.csproj --configuration Release --no-restore --output artifacts/publish
```

Публікувати лише Web-проєкт: клієнтські ресурси включаються автоматично, тести – ні. Для Windows/IIS потрібні ASP.NET Core 10 Hosting Bundle, HTTPS, SQL, приватні облікові дані, належні права доступу й постійні захищені ключі Data Protection. Базова конфігурація передбачає використання одного процесу вебзастосунку.
