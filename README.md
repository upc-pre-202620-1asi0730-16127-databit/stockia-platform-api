# StockIA Platform API

Backend de **StockIA** (DataBite Corp): API REST en **ASP.NET Core (.NET 10)** para la Web Application en Vue
([Jesusho22/stockia-webapp](https://github.com/Jesusho22/stockia-webapp)), con un **modelo de Machine Learning**
de pronóstico de demanda entrenado en Python y ejecutado dentro de la API en formato ONNX.

El código está organizado en los **8 Bounded Contexts del Capítulo IV del informe** y sigue la estructura del
ejemplo del curso (`catch-up-platform`) y del proyecto guía **QULLQA**: monolito modular con un `AppDbContext`,
DDD por bounded context, EF Core + MySQL con **migraciones**, rutas kebab-case (`api/v1/[controller]`),
OpenAPI + **Scalar**, `Result` + ProblemDetails, recursos `.resx` en inglés/español, Cortex.Mediator para
eventos de dominio y JWT propio con BCrypt.

| Workflow de GitHub Actions | Qué hace |
|---|---|
| `ci.yml` | Compila la solución en Release en cada push y pull request |
| `ef-migrations.yml` | Crea una migración de EF Core y la sube a la misma rama (ver 6.1) |
| `ml.yml` | Pruebas del pipeline de Machine Learning y reentrenamiento (cambios en `ml/`) |

Este repo todavía **no** tiene proyecto de pruebas .NET, smoke test ni E2E (ver 6 y 9).

---

## 1. Arquitectura

### 1.1 Bounded Contexts (Capítulo IV)

| Carpeta | Bounded Context | Qué hace | Componentes del C4 que implementa |
|---|---|---|---|
| `Iam/` | Identity & Access Management | Inicio de sesión con JWT, roles, equipo, cambio y **recuperación de contraseña**, **bloqueo de cuenta** | Login Controller, Account Lock Service, Session Manager, Password Reset Service, Password Change Service |
| `RestaurantRegistration/` | Restaurant Registration | Alta del restaurante con su dueño (primer Administrador), su suscripción gratuita (pendiente de tarjeta) y datos del restaurante | Restaurant Onboarding Controller, Plan Selection, Profile Management |
| `SubscriptionPayments/` | Subscription & Payments | Planes con sus límites y funciones (Essential, Starter, Professional), suscripción, **pagos con Stripe** (Checkout, portal y webhook firmado) y bloqueo de acceso mientras la tarjeta o el pago no se confirma | Subscription Controller, Stripe Payment Adapter, Plan Validation |
| `StockManagement/` | Stock Management | Insumos (lotes) con vencimiento, estado y costo; descuento de stock; registro de consumos | Add / Modify / Remove Supplies, Inventory Aggregator |
| `RecipesManagement/` | Recipes Management | Recetas (platos) y **ventas**: valida stock y descuenta insumos al vender ("Dish Sold") | Recipe CRUD Controller, Ingredient Deduction Engine |
| `MlRecommendations/` | ML & Recommendations | Pronóstico de demanda con el modelo ONNX, clima y calendario peruano; recomendaciones de compra y menú | Sales Data Collector, Demand Forecasting Engine, Weather API Adapter, Menu Recommendation Engine |
| `NotificationsMessaging/` | Notifications & Messaging | Alertas de stock y vencimiento, entrega por WhatsApp/correo (simulada), correos transaccionales | Alert Event Listener, SendGrid Adapter (simulado) |
| `AnalyticsDashboard/` | Analytics & Dashboard | KPIs del panel y **ahorro semanal** (solo Administrador) | Metrics View Updater, Alerts Panel, Demand Prediction View, Weekly Savings Calculator |
| `Shared/` | — | `Result`, `Quantity` (32 decimales), UnitOfWork, `AppDbContext`, migraciones, convención kebab-case, seed demo | — |

Descartados por el equipo (StockIA trabaja con **un solo restaurante**): Gamification Engine, Multi-Branch
Consolidator y Account Deactivation Component.

### 1.2 Capas de cada bounded context

```
<BoundedContext>/
├── Domain/
│   ├── Model/Aggregates · Entities · ValueObjects · Commands · Queries · Events
│   ├── Repositories/          interfaces
│   └── Services/              reglas puras (p. ej. StockAllocationService, AccountLockService)
├── Application/
│   ├── Errors/                enum de errores del contexto (títulos de los ProblemDetails)
│   ├── Services/              interfaces I*CommandService / I*QueryService
│   ├── Internal/CommandServices · QueryServices · EventHandlers · OutboundServices
│   └── ACL/                   implementación de la facade para otros contextos
├── Infrastructure/
│   └── Persistence/EFC/Configuration/Extensions · Repositories   (+ servicios externos)
├── Interfaces/
│   ├── ACL/                   I<Contexto>ContextFacade + DTOs que ven los otros contextos
│   └── REST/                  Controllers · Resources · Transform (assemblers)
└── Resources/                 <Contexto>Messages.resx / .es.resx
```

Igual que en `catch-up-platform`: `Shared/Application/Patterns/Result.cs`,
`Shared/Infrastructure/Interfaces/ASP/Configuration/KebabCaseRouteNamingConvention.cs`,
`Shared/Infrastructure/Persistence/EFC/{Configuration,Interceptors,Migrations,Repositories}`,
`Resources/SharedResource*.resx`, `AddOpenApi` + `MapScalarApiReference`, `AddProblemDetails` +
`UseExceptionHandler` y `Database.Migrate()` al arrancar.

### 1.3 Comunicación entre contextos

Un contexto nunca usa los repositorios ni las tablas de otro: llama a su **facade ACL**
(`Interfaces/ACL`), normalmente a través de un *outbound service* propio (`ExternalStockService`,
`ExternalIamService`…). Ejemplos:

- Recipes Management → Stock Management: `CheckAvailability`, `DeductStock` y `PricesOf` al vender o listar platos.
- Restaurant Registration → IAM (`CreateOwnerAccount`) y → Subscription & Payments (`CreateDefaultSubscription`) al registrar un restaurante, en una sola transacción.
- IAM → Notifications & Messaging (`SendEmail`) para el enlace de recuperación de contraseña.
- Analytics & Dashboard → Stock, Recipes, ML y Notifications para el resumen y el ahorro semanal.

Eventos de dominio: `StockLevelChangedEvent` (Stock → Notifications genera alertas) y
`DemandForecastGeneratedEvent` (ML → recomendaciones).

Detalles técnicos:
- **Base de datos:** MySQL 8 con `MySql.EntityFrameworkCore`, tablas en `snake_case`, esquema creado por las
  migraciones de `Shared/Infrastructure/Persistence/EFC/Migrations` (ver 6.1).
- **Cantidades con 32 decimales:** `Quantity` es un entero `BigInteger` escalado ×10^32, guardado como
  `varchar(80)` y enviado en JSON como texto (`"1.12345678901234567890123456789012"`).
- **Zona horaria:** las fechas de negocio se calculan con la hora de Lima (`IRestaurantClock`); las ventas se guardan en UTC.
- **Errores:** `application/problem+json`; `title` es el código (`CannotSell`, `AccountLocked`…) y
  `details` trae datos extra (insumos faltantes, intentos restantes, minutos de bloqueo).

---

## 2. Endpoints

Todas las rutas empiezan por `/api/v1` y siguen la convención kebab-case. Salvo las públicas, requieren
`Authorization: Bearer <token>`. **ADMIN** = solo Administrador (el Empleado recibe 403).
Referencia interactiva de los endpoints: **Scalar** en `http://localhost:5000/scalar` en local y en `https://<servicio>.onrender.com/scalar` en Render (documento OpenAPI en `/openapi/v1.json`; `/` y `/swagger` redirigen a Scalar). Para probar endpoints protegidos, inicia sesión con `POST /authentication/sign-in` y pega el token en el esquema *Bearer* de Scalar.

| Contexto | Método y ruta | Acceso | Descripción |
|---|---|---|---|
| — | `GET /health` | Pública | Estado de la API y del modelo ML |
| IAM | `POST /authentication/sign-in` | Pública | Usuario + JWT. 401 con `details.remainingAttempts`; tras 5 errores, 423 `AccountLocked` (15 min) |
| IAM | `POST /authentication/password-reset-requests` | Pública | Envía el enlace de recuperación por correo (misma respuesta exista o no el correo) |
| IAM | `POST /authentication/password-resets` | Pública | Nueva contraseña con el código del enlace; también desbloquea la cuenta |
| IAM | `GET /users` | ADMIN | Equipo del restaurante (incluye `locked`) |
| IAM | `GET /users/me`, `GET /users/{id}` | Usuario | Perfil |
| IAM | `POST /users` | ADMIN | Invita un miembro (contraseña temporal `stockia123`) |
| IAM | `PATCH /users/{id}`, `POST /users/{id}/change-password` | El propio usuario | Perfil y cambio de contraseña (verifica la actual) |
| IAM | `PATCH /users/{id}/role`, `POST /users/{id}/unlock`, `DELETE /users/{id}` | ADMIN | Rol, desbloqueo y retiro (siempre queda un Administrador) |
| Restaurant Registration | `POST /restaurant-registrations` | Pública | Registra restaurante + dueño (Administrador) + plan gratuito (queda `INCOMPLETE` hasta guardar la tarjeta en Stripe) y devuelve el JWT |
| Restaurant Registration | `GET /restaurants/current` / `PUT` | Usuario / ADMIN | Datos del restaurante |
| Subscription & Payments | `GET /plans` | Pública | Planes (Essential, Starter, Professional) con precios mensual y anual, y sus límites y funciones (`entitlements`) |
| Subscription & Payments | `GET /subscriptions/current` | ADMIN | Plan actual: estado (`ACTIVE`, `PAST_DUE`, `CANCELED`, `INCOMPLETE`), intervalo, tarjeta guardada y cancelación pendiente |
| Subscription & Payments | `POST /subscriptions/checkout-sessions` | ADMIN | `{planId, billingInterval}` devuelve `{url}` de Stripe Checkout (guardar tarjeta en el plan gratuito, pago en los de pago); con `url: null` el cambio se aplicó sin salir. **Nunca activa un plan por sí sola** |
| Subscription & Payments | `GET /subscriptions/usage` | ADMIN | Cuánto usa el restaurante de cada límite de su plan (usuarios, insumos, platos, ventas y pronósticos del mes) |
| Subscription & Payments | `POST /subscriptions/portal-session` | ADMIN | URL del portal de facturación de Stripe (cambiar tarjeta, cancelar) |
| Subscription & Payments | `POST /webhooks/stripe` | Pública, con firma | Eventos de Stripe: verifica la firma y aplica cada evento una sola vez |
| Stock Management | `GET/POST /inventory-items`, `GET/PUT/DELETE /inventory-items/{id}` | Usuario | Insumos (lotes) |
| Recipes Management | `GET/POST /recipes`, `GET/PUT/DELETE /recipes/{id}` | Usuario | Platos; `price` = suma del costo de sus ingredientes |
| Recipes Management | `GET /sales?from&to`, `GET /sales/{id}` | Usuario | Historial (más reciente primero) |
| Recipes Management | `POST /sales` | Usuario | `{recipeId, quantity, channel}`; 422 `CannotSell` si falta stock o está vencido |
| Recipes Management | `POST /sales/{id}/void` | Usuario | Anula la venta (los insumos usados no regresan); 409 si ya estaba anulada |
| ML & Recommendations | `GET /demand-forecasts`, `GET /demand-forecasts/latest`, `GET /demand-forecasts/model` | Usuario | Pronósticos y estado del modelo |
| ML & Recommendations | `POST /demand-forecasts` | Usuario | `{horizonDays}` (1–7) genera uno nuevo |
| ML & Recommendations | `GET /recommendations`, `POST /recommendations/{id}/apply` | ADMIN | Recomendaciones de compra y menú |
| Notifications & Messaging | `GET/POST /alerts`, `PUT/DELETE /alerts/{id}` | Usuario | Alertas |
| Notifications & Messaging | `POST /alerts/{id}/deliveries`, `POST /alerts/{id}/acknowledge` | Usuario | Envío por canal / atender |
| Analytics & Dashboard | `GET /dashboard/summary` | Usuario | KPIs del día |
| Analytics & Dashboard | `GET /dashboard/weekly-savings` | ADMIN | Ahorro semanal (stock rescatado y merma vs. semana anterior) |

`DataBit.StockIA.Platform/DataBit.StockIA.Platform.http` trae ejemplos listos para usar.

Un restaurante con la suscripción `INCOMPLETE` recibe **402 `SubscriptionRequired`** en todo menos identidad, perfil y suscripción. Un plan que no permite algo responde **402 `PlanLimitReached`** o **`FeatureNotInPlan`**, con `details.requiredPlan`.

---

## 3. Reglas de negocio implementadas

- **Ventas sin stock no se registran.** Antes de vender se revisan todos los ingredientes; si falta alguno,
  422 con el motivo de cada insumo (`NOT_FOUND`, `EXPIRED`, `INSUFFICIENT`). No hay descuentos parciales.
- **Lotes vencidos no se usan** y, entre los lotes válidos, se consume primero el **más fresco**.
- **Precio del plato** = Σ (cantidad del ingrediente × costo unitario del lote que se usaría).
- **Cantidades exactas con 32 decimales** en insumos, recetas y descuentos.
- **Roles:** Administrador y Empleado. El Empleado no ve equipo, recomendaciones, suscripción, datos
  financieros del ahorro semanal ni edita el restaurante (la API responde 403 aunque se llame directamente).
- **Bloqueo de cuenta:** 5 contraseñas incorrectas seguidas bloquean la cuenta 15 minutos (incluso con la
  contraseña correcta). Un inicio de sesión correcto reinicia el conteo; el Administrador puede desbloquear
  y la recuperación de contraseña también desbloquea.
- **Recuperación de contraseña:** código de 6 dígitos dentro de un enlace enviado por correo; vence en
  30 minutos, admite 5 intentos y sirve una sola vez. Solo se guarda el hash del código. La respuesta no
  revela si el correo existe.
- **Ahorro semanal (últimos 7 días):** *stock rescatado* = valor de lo que las ventas usaron de lotes a
  ≤ 3 días de vencer; *merma* = lotes que vencieron en la semana con stock. Ahorro estimado = rescatado +
  la reducción de la merma frente a la semana anterior (si bajó).
- **Alertas automáticas:** sin stock, bajo el mínimo, por vencer (≤ 3 días) y vencido; al cambiar el stock
  y cada hora. Una alerta **CRITICAL** solo se atiende después de entregarse por WhatsApp y correo.
- **Recomendaciones:** con cada pronóstico se propone comprar lo que falta ("Comprar X kg de … antes del
  dd/MM") y cambios de menú si un plato sube ≥ 15 % o baja ≥ 20 %.
- **Registro del restaurante:** restaurante, Administrador y plan gratuito en una sola transacción. La suscripción queda `INCOMPLETE` hasta que el Administrador guarda una tarjeta en Stripe (se valida, no se cobra).
- **Planes y límites:** Essential (gratis): 1 usuario, 50 insumos, 10 platos, 100 ventas al mes, sin pronósticos. Starter (S/ 39): 5 usuarios, 50 platos, 30 pronósticos al mes y reportes de sostenibilidad. Professional (S/ 79): sin topes y con todas las funciones. El plan anual tiene 30 % de descuento.
- **Pagos con Stripe:** las tarjetas se escriben en páginas de Stripe, la plataforma nunca las ve. Un plan de pago empieza, cambia o termina **solo por el webhook firmado** de Stripe; cada evento se aplica una vez (idempotencia) y las facturas quedan en `payment_transactions`.
- **Bajar de plan:** nunca se borra nada. Bajar a Essential cancela la suscripción en Stripe de inmediato, sin reembolso.
- **Pago fallido:** la suscripción pasa a `PAST_DUE` y conserva el plan durante una gracia de 7 días (los reintentos de Stripe no la extienden). Al terminar, vuelve a Essential. Una tarea en segundo plano (`Subscriptions:LifecycleIntervalMinutes`, 60 por defecto) revisa esto y también las cancelaciones que Stripe nunca confirmó.
- **Usuarios de más:** si el plan permite menos usuarios que los que hay, conservan el acceso los Administradores y luego los empleados más antiguos; los demás reciben 403 `AccountSuspended` (no se borran y vuelven al subir de plan).

---

## 4. Cómo ejecutarla

### Opción A — Docker (recomendada)

```bash
docker compose up --build
```

Levanta MySQL 8.4 y la API en `http://localhost:5000` (Scalar en `/scalar`). Al arrancar se aplican las
migraciones y se cargan los datos demo. En este modo la API devuelve la copia del correo de recuperación
(demo), porque el envío de correos es simulado.

### Opción B — .NET local (Rider, Visual Studio o terminal)

Requisitos: .NET SDK 10 y un MySQL 8 local (`root`/`root`, puerto 3306; ver `appsettings.Development.json`).

```bash
dotnet run --project DataBit.StockIA.Platform
# Si tu MySQL tiene otra contraseña:
ConnectionStrings__DefaultConnection="server=127.0.0.1;port=3306;user=root;password=TU_CLAVE;database=stockia;SslMode=Preferred" \
  dotnet run --project DataBit.StockIA.Platform
```

### Variables de entorno (producción)

| Variable | Ejemplo | Uso |
|---|---|---|
| `STOCKIA_DB_HOST`, `STOCKIA_DB_PORT` | `mysql.example.com`, `3306` | Servidor MySQL |
| `STOCKIA_DB_USER`, `STOCKIA_DB_PASSWORD`, `STOCKIA_DB_NAME` | `stockia`, `***`, `stockia` | Credenciales |
| `STOCKIA_DB_SSLMODE` | `Required` | `Preferred` en local, `Required` en la nube |
| `STOCKIA_JWT_SECRET` | 32+ caracteres aleatorios | Firma de los tokens |
| `STOCKIA_CORS_ORIGINS` | `https://stockia.vercel.app` | Orígenes extra (separados por coma) |
| `Iam__PasswordReset__ResetLinkBaseUrl` | `https://stockia.vercel.app` | Dominio de la Web App para el enlace del correo |
| `Iam__PasswordReset__ExposeSimulatedEmail` | `false` | `true` solo en demos: la API devuelve la copia del correo simulado |
| `PORT` | `8080` | Puerto (Render lo define solo; el `Dockerfile` escucha en `8080`) |
| `STOCKIA_STRIPE_SECRET_KEY` | `sk_test_...` | Clave secreta de Stripe (modo test mientras no haya cobros reales) |
| `STOCKIA_STRIPE_WEBHOOK_SECRET` | `whsec_...` | Secreto de firma del webhook: el de la CLI en local, el del destino de webhook en la nube |
| `STOCKIA_WEBAPP_URL` | `https://stockia.vercel.app` | URL de la Web App (con su subruta si la tiene, sin `/` final): a ella vuelve Stripe |
| `STOCKIA_STRIPE_PRICE_STARTER_MONTHLY` / `_ANNUAL` | `price_...` | Ids de los precios de Starter en Stripe |
| `STOCKIA_STRIPE_PRICE_PROFESSIONAL_MONTHLY` / `_ANNUAL` | `price_...` | Ids de los precios de Professional en Stripe |

Las variables de Stripe **nunca** van en el repositorio, en `appsettings*.json` ni en la Web App. Si faltan, la API arranca igual y los endpoints de pago responden 503 `PaymentGatewayNotConfigured`.

Otras opciones en `appsettings.json`: `Seed:DemoData`, `OpenApi:Enabled`, `Weather:Enabled` (si es `false`
usa la climatología de Lima), `Restaurant:TimeZone`, `Iam:InvitationTemporaryPassword`.

### Cuentas demo

| Rol | Email | Contraseña |
|---|---|---|
| Administrador | `admin@databitecorp.com` | `stockia123` |
| Empleado | `empleado@databitecorp.com` | `stockia123` |

El seed crea el restaurante "DataBite Corp — Restaurante Demo", 10 insumos (con un lote vencido, uno por
vencer, uno sin stock y dos lotes de pollo para la regla del lote más fresco), 4 recetas, 120 días de
ventas, el registro de consumos de las dos últimas semanas (para el ahorro semanal) y un primer pronóstico ML.

---

## 5. Conexión con la Web Application

En el repo `stockia-webapp` (rama `main`):

```bash
npm install
npm run dev          # usa VITE_STOCKIA_API_URL=http://localhost:5000/api/v1 (.env.development)
```

La Web App tiene las mismas 8 carpetas de bounded context (`iam`, `restaurant-registration`,
`stock-management`, `recipes-management`, `ml-recommendations`, `notifications-messaging`,
`analytics-dashboard`, `subscription-payments`) más `shared`. Para producción se cambia
`VITE_STOCKIA_API_URL` y se agrega el dominio a `STOCKIA_CORS_ORIGINS` (los `*.vercel.app` ya están permitidos).

---

## 6. Pruebas y CI

| Qué | Dónde | Cómo correrlo |
|---|---|---|
| Compilación de la solución | `DataBit.StockIA.Platform.sln` | `dotnet build -c Release` |
| Pruebas del pipeline ML | `ml/tests` | `cd ml && python -m pytest` |

**Pendiente:** no hay proyecto de pruebas .NET (reglas de planes, ciclo de vida, webhooks), smoke test ni E2E. Los
casos mínimos están en `pendientes-plan-entitlements.md` (P10).

Workflows de GitHub Actions:
- **`ci.yml`** (cada push/PR): compila la solución en Release.
- **`ef-migrations.yml`**: crea una migración y la sube a la misma rama (ver 6.1).
- **`ml.yml`** (cambios en `ml/` o a mano): pruebas del pipeline y reentrenamiento con clima real.
- **`deploy-render.yml`** (push a `main` o a mano): compila, llama al *Deploy Hook* de Render y espera a que la API responda (ver 8). Si falta la variable `RENDER_SERVICE_URL` el trabajo se omite.

### 6.1 Migraciones

El esquema se crea con migraciones de EF Core (`Shared/Infrastructure/Persistence/EFC/Migrations`) y la API
las aplica al arrancar (`Database.Migrate()`). Después de cambiar el modelo:

```bash
dotnet tool install --global dotnet-ef
dotnet ef migrations add NombreDelCambio --project DataBit.StockIA.Platform \
  --output-dir Shared/Infrastructure/Persistence/EFC/Migrations
```

Sin .NET local: escribe el nombre en `.github/ef-migration-request`, haz push y el workflow
`ef-migrations.yml` agrega la migración a la rama. El CI falla si el modelo tiene cambios sin migración.

---

## 7. Modelo de Machine Learning (pronóstico de demanda)

### 7.1 Qué predice

Las **unidades vendidas por plato y por día** para los próximos **7 días**. Con eso la API calcula el
consumo de insumos de las recetas y genera las recomendaciones de compra y menú.

### 7.2 De dónde sale la data

| Fuente | Qué aporta | Acceso |
|---|---|---|
| **Generador sintético** (`ml/stockia_ml/data/synthetic.py`) | Historial 2023–2025 de 12 restaurantes peruanos (cevichería, pollería, menú criollo, pizzería, chifa y el perfil del demo, 2 de cada uno) | Se **crea** localmente; semilla fija 2026, reproducible |
| **Open-Meteo** (`weather.py`) | Temperatura máxima y lluvia diarias de Lima: API *archive* para entrenar y API *forecast* para predecir | Gratis, **sin API key**. Si no responde se usa la climatología mensual de Lima |
| **Calendario peruano** (`calendar_pe.py`) | Feriados nacionales (incluidos los nuevos: 7 jun desde 2024, 23 jul desde 2023, 6 ago, 9 dic), Jueves/Viernes Santo, vísperas y quincena | Código propio, verificado contra el paquete `holidays` |
| **Ventas reales de StockIA** (`api_export.py`) | Las ventas guardadas por la API, agregadas por plato y día | Se **descargan** de la propia API con un usuario Administrador |

**¿Por qué datos sintéticos?** StockIA aún no tiene historial real, y los datasets públicos de
restaurantes son de otros países (otros feriados, clima y hábitos) o piden cuenta para descargarse
(Kaggle). El generador reproduce patrones conocidos del mercado limeño:
día de la semana distinto por tipo de restaurante, quincena (días 1, 15, 16 y fin de mes), feriados y
vísperas, diciembre y julio (gratificación), calor → más ceviche y ensaladas, frío → más sopas,
garúa → menos clientes, tendencia lenta por plato, promociones cortas y ruido Poisson-Gamma.
Cuando haya ventas reales suficientes, el modelo se reentrena con ellas (sección 7.6).

### 7.3 Variables (14)

| Grupo | Variables |
|---|---|
| Historial del plato (≥ 7 días de antigüedad) | `lag_7`, `lag_14`, `mean_7_13`, `mean_7_34`, `same_weekday_mean_4w` |
| Calendario | `day_of_week`, `is_weekend`, `day_of_month`, `month`, `is_holiday`, `is_holiday_eve`, `is_payday_window` |
| Clima | `temp_max_c`, `precipitation_mm` |

Todos los rezagos tienen al menos 7 días, así que los 7 días del horizonte se predicen
directamente, sin encadenar predicciones. Se necesitan 34 días de historial; con menos de 14 días con
ventas, la API usa un **baseline** (promedio del mismo día de la semana) y lo indica en la respuesta
(`method: BASELINE`).

### 7.4 Algoritmo y resultados

`HistGradientBoostingRegressor` de scikit-learn con pérdida **Poisson** (adecuada para conteos de
unidades). Validación temporal: las últimas 8 semanas no se usan para entrenar.

| Métrica (últimas 8 semanas, 2 912 filas) | Modelo | Mismo día semana (4 sem.) | Mismo día semana pasada |
|---|---|---|---|
| WAPE (error absoluto / unidades) | **0.287** | 0.299 | 0.380 |
| MAE (unidades) | **9.45** | 9.82 | 12.48 |
| Sesgo | -0.007 | -0.029 | -0.001 |
| WAPE en feriados, vísperas y quincena | **0.318** | 0.339 | — |
| Sesgo en esos días | **+0.002** | -0.078 | — |

La mayor ganancia está en los días especiales: el baseline se queda corto (‑7.8 %) en feriados y
quincenas, y el modelo no tiene ese sesgo. Con clima real de Open-Meteo (CI) el resultado es
WAPE 0.287 vs 0.305.

La **confianza** que muestra la Web App es `1 − WAPE` de validación (0.71), multiplicada por la
cobertura del historial del restaurante.

### 7.5 Cómo llega a la API

1. `train.py` exporta el modelo a **ONNX** (`ml/models/demand_model.onnx`, entrada `features`, salida
   `units`) junto con `model_metadata.json` (versión, orden de variables, métricas) y
   `parity_fixture.json` (casos de prueba).
2. El `.csproj` copia esos archivos a la salida y `OnnxDemandModel` (`MlRecommendations/Infrastructure/MachineLearning`) los carga con
   `Microsoft.ML.OnnxRuntime`; si el orden de variables no coincide, el modelo se desactiva y se usa el
   baseline.
3. `DemandFeatureBuilder` (C#) arma las mismas 14 variables que `features.py`. La prueba
   `ModelParityTests` verifica que las variables y las predicciones de C# coinciden con las de Python
   (diferencia ≈ 5·10⁻⁵).

### 7.6 Reentrenar

```bash
cd ml
python -m venv .venv && source .venv/bin/activate
pip install -r requirements.txt          # versiones fijadas (skl2onnx necesita scikit-learn 1.6.1)
python -m pytest                          # 16 pruebas del pipeline

# Solo datos sintéticos + clima real (o --weather climatology sin internet)
python -m stockia_ml.train --weather open-meteo

# Con ventas reales de la API
python -m stockia_ml.data.api_export --api http://localhost:5000/api/v1 \
       --email admin@databitecorp.com --password stockia123
python -m stockia_ml.train --data data/processed/stockia_sales.csv --with-synthetic
```

Se reescriben los archivos de `ml/models/`; basta con recompilar la API. Antes de publicar un modelo
nuevo hay que subir `model_version` y revisar que `metrics.json` siga mejor que el baseline.

### 7.7 Límites conocidos

- Hoy aprende de datos simulados: sus números son orientativos hasta reentrenar con ventas reales
  (idealmente 3 meses o más por restaurante).
- No conoce eventos locales (partidos, ferias) ni promociones del propio restaurante.
- El clima es el de Lima; para otras ciudades se usan las coordenadas del restaurante en Open-Meteo,
  pero el entrenamiento solo vio clima limeño.

---

## 8. Despliegue en Render

| Pieza | Servicio |
|---|---|
| API | Render, Web Service con el `Dockerfile` de la raíz (escucha en `8080` y respeta `PORT`) |
| MySQL | Un MySQL accesible desde Render con SSL (por ejemplo Amazon RDS for MySQL, con grupo de seguridad restringido y `STOCKIA_DB_SSLMODE=Required`) |
| Web App | Vercel o similar, con `VITE_STOCKIA_API_URL=https://<servicio>.onrender.com/api/v1` |
| Referencia de endpoints | Scalar en `https://<servicio>.onrender.com/scalar` |
| Stripe | Modo test: un **destino de webhook** apunta a la API |

Las variables se escriben en *Environment* del servicio de Render y se reinicia después: las de la base y la API
(sección 4), las de Stripe (sección 4) y `STOCKIA_CORS_ORIGINS` con el **origen** de la Web App. Las migraciones se
aplican solas al arrancar.

**Cómo se despliega.** `.github/workflows/deploy-render.yml` corre en cada push a `main`: compila, llama al *Deploy Hook* del
servicio y espera a `GET /api/v1/health`. Así el despliegue queda registrado en *Deployments* de GitHub (entorno `production`,
con el enlace a Scalar). Hay que configurar, en GitHub → *Settings → Secrets and variables → Actions*:

| Nombre | Tipo | Valor |
|---|---|---|
| `RENDER_DEPLOY_HOOK_URL` | Secreto | URL del *Deploy Hook* (Render → el servicio → *Settings → Deploy Hook*). Es secreta: no va en el repo ni en chats |
| `RENDER_SERVICE_URL` | Variable | URL pública del servicio, sin `/` final (ej. `https://stockia-platform-api.onrender.com`) |

Si en Render está activado el *Auto-Deploy* (*Settings → Build & Deploy*), se desactiva para que un push no despliegue dos veces.
Sin `RENDER_SERVICE_URL` el workflow no corre; entonces el despliegue depende solo del *Auto-Deploy* de Render y no aparece en GitHub.

**Webhook de Stripe en la nube** (*Developers → Webhooks*): tipo Webhook, estilo de carga **instantánea**, una versión de API
concreta, URL `https://<servicio>.onrender.com/api/v1/webhooks/stripe` y estos eventos: `checkout.session.completed`,
`customer.subscription.created`, `customer.subscription.updated`, `customer.subscription.deleted`, `invoice.paid`,
`invoice.payment_failed`. El `whsec_...` que muestra el destino va en `STOCKIA_STRIPE_WEBHOOK_SECRET` de Render (no se
reutiliza el de la CLI). En **local** no hay destino: se usa
`stripe listen --all-snapshot --forward-to http://localhost:5000/api/v1/webhooks/stripe`.

También hay que crear en Stripe los 4 precios recurrentes en PEN (Starter 39.00 mensual y 327.60 anual, Professional 79.00 y
663.60) y configurar el portal de facturación sin cambio de plan. El servicio gratuito de Render se duerme: la primera
petición tarda y los webhooks se reintentan.

La Web App usa rutas sin `#` y Stripe vuelve a `/app/settings/plans`: el hosting debe devolver `index.html` para cualquier ruta.

---

## 9. Pendientes / simulaciones

- **Simulados** detrás de interfaces (`INotificationSender`): WhatsApp y correo. El correo de recuperación se registra en
  el log (y en modo demo se devuelve en la respuesta). El pago ya **no** es simulado: usa Stripe.
- **Por hacer:** funciones prometidas que ningún código aplica todavía (alertas críticas en tiempo real, automatización,
  integraciones externas), canales de alerta por plan, que el Administrador elija a quién suspender (hoy es automático),
  pruebas automáticas y CI con pruebas. El detalle está en `pendientes-plan-entitlements.md`.
- Sensores IoT: fuera del alcance de esta versión.
- Descartados por el equipo (un solo restaurante): Gamification Engine, Multi-Branch Consolidator y Account
  Deactivation Component del C4.

---

## 10. Flujo de trabajo (Git Flow)

| Rama | Para qué | Sale de | Entra a |
|---|---|---|---|
| `main` | Lo que está publicado. Nunca se trabaja directo | — | — |
| `develop` | Integración de lo que ya se revisó | `main` | `main` (versión) |
| `feature/<contexto-o-tema>` | Un bounded context o un tema = una feature (`feature/iam`, `feature/stripe-payments`) | `develop` | `develop` por pull request |
| `fix/<tema>` | Corrección no urgente | `develop` | `develop` |
| `docs/<tema>`, `chore/<tema>` | Documentación y mantenimiento | `develop` | `develop` |
| `hotfix/<tema>` | Error urgente en producción | `main` | `main` y `develop` |

Reglas:
1. Se crea la rama desde `develop` actualizado y se hacen **commits pequeños, uno por capa o por cambio** (dominio,
   persistencia, aplicación, interfaz, textos), de modo que cada uno compile.
2. Mensaje de commit convencional, en inglés e imperativo: `tipo(contexto): qué hace`.
   Tipos usados: `feat`, `fix`, `docs`, `chore`, `build`, `refactor`, `test`. Ejemplo:
   `feat(subscription-payments): apply verified Stripe webhooks once to start, change and end plans`.
3. **Sin líneas `Co-Authored-By`** en los commits ni en las descripciones de los pull requests.
4. Los commits se arman por nombre de archivo (`git add <archivos>`), nunca con `git add -A`, y no llevan secretos ni
   archivos locales (`appsettings.Development.json`, `.env`).
5. Se sube la rama (`git push -u origin <rama>`) y se abre un pull request hacia `develop`; se revisa y se fusiona. Nadie
   hace push directo a `main` ni a `develop`.
6. Cuando `develop` está listo para publicar, un pull request de `develop` a `main`. Al fusionarlo, `deploy-render.yml` despliega la API en Render.
7. Cada cambio del modelo lleva su migración de EF Core (ver 6.1) en la misma rama.
8. Cada feature se cierra con su revisión antes de abrir la siguiente.
