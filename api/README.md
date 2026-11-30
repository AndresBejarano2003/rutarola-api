# RutaRola — API

Backend de RutaRola: ASP.NET Core Web API (.NET 10, C#), PostgreSQL con EF Core + Npgsql (Code First),
multiempresa. Lo consumen el frontend Angular (`RutaRolaApp/`, publicado en https://app.rutarola.com)
y la futura app móvil.

## Estructura

```
api/
├── RutaRola.sln
├── Directory.Build.props        net10.0, nullable (advertencias de null = error)
├── src/
│   ├── RutaRola.Api/            Program.cs, Configuracion/ (servicios, JSON, Serilog, OpenAPI), Errores/, Seguridad/, Controllers/
│   ├── RutaRola.Application/    Comun/ (IContextoUsuario, ErrorNegocio, Paginacion/ListaPaginada, Reclamos) + servicios, DTOs, validadores por módulo
│   ├── RutaRola.Domain/         Comun/ (Entidad, EntidadEmpresa, Persona), Enums/, Seguridad/ (Roles, Permisos), Personas/, Operacion/, Finanzas/, Comunicacion/
│   └── RutaRola.Infrastructure/ Persistencia/ (RutaRolaDbContext, Configuraciones/, Migraciones/, Seed/), DependencyInjection.cs
├── tests/RutaRola.Tests/        xUnit + Testcontainers (PostgreSQL real) + WebApplicationFactory
├── Dockerfile                   multi-stage, escucha en $PORT
└── docker-compose.yml           PostgreSQL 17 + API para desarrollo
```

## Correr en local

Requisitos: .NET SDK 10, Docker Desktop encendido, `dotnet-ef` (`dotnet tool install -g dotnet-ef`).

**Opción A, todo en Docker:**

```bash
cd api
cp .env.example .env        # y cambia las claves
docker compose up --build   # API en http://localhost:8080 · docs en http://localhost:8080/docs
```

En desarrollo el contenedor aplica migraciones y seed al arrancar (`BaseDatos__MigrarAlIniciar=true`).

**Opción B, API con `dotnet run` y Postgres en Docker:**

```bash
cd api
docker compose up -d db
dotnet user-secrets --project src/RutaRola.Api set "ConnectionStrings:RutaRola" "Host=localhost;Port=5432;Database=rutarola;Username=rutarola;Password=<POSTGRES_PASSWORD de .env>"
dotnet user-secrets --project src/RutaRola.Api set "Seed:Admin:Password" "<clave del admin demo>"
dotnet user-secrets --project src/RutaRola.Api set "Jwt:Clave" "$(openssl rand -base64 48)"
dotnet run --project src/RutaRola.Api            # http://localhost:8080/docs
```

Usuario demo: `admin` (o `admin@rutarola.com`) con la clave de `Seed__Admin__Password`, rol AdminEmpresa
de la empresa "RutaRola Demo".

**Datos de ejemplo (solo desarrollo):** con `Seed:Demo:Habilitado` (activo en `appsettings.Development.json`)
y `Seed__Demo__Password` (`SEED_DEMO_PASSWORD` en `.env`), el seed crea una vez los mismos datos del modo
local del frontend: 5 colegios de Neiva con sus cursos, 5 vehículos, 8 empleados, 8 acudientes, 12
estudiantes, 4 rutas (R-01…R-04) y 3 asignaciones (R-04 sin asignar; fecha fin vacía = indefinida), 6 facturas
(febrero–noviembre del año en curso) con sus recibos hasta el último mes pagado (FAC-0002, -0004 y -0006 quedan en
mora), 4 cotizaciones y 3 programaciones de cobro con envíos de ejemplo (uno FALLIDO). Cada sección se crea
una sola vez (si la empresa no tiene colegios, rutas o facturas): una base de una fase anterior recibe solo lo nuevo. Las fechas de creación
son históricas (enero del año en curso; recibos en su fecha de pago), como en el modo local, para que la campana y
el tablero no los traten como registros nuevos. Los empleados y acudientes ingresan con inicial del nombre + primer apellido (`jcardenas`
conductor, `ycharry` monitora, `mperez` acudiente…) y esa contraseña. En la Opción B:
`dotnet user-secrets --project src/RutaRola.Api set "Seed:Demo:Password" "<clave>"`.

### Comandos frecuentes

```bash
dotnet build                                   # desde api/
dotnet test                                    # requiere Docker (Testcontainers levanta un Postgres)
dotnet test --filter "FullyQualifiedName~Multiempresa"

# Nueva migración (después de cambiar entidades o configuraciones)
dotnet ef migrations add <NombreEnPascalCase> -p src/RutaRola.Infrastructure -s src/RutaRola.Infrastructure -o Persistencia/Migraciones
# Aplicar migraciones + seed (local o en el despliegue)
dotnet run --project src/RutaRola.Api -- migrar
```

## Variables de entorno

| Variable | Obligatoria | Descripción |
|---|---|---|
| `ConnectionStrings__RutaRola` | sí | Cadena de conexión de PostgreSQL: formato Npgsql (`Host=…;Port=5432;Database=…;Username=…;Password=…;SSL Mode=Require`) o la URL del proveedor (`postgresql://usuario:clave@host/base?sslmode=require`, Render/Neon), que `CadenaConexion` convierte. |
| `ASPNETCORE_ENVIRONMENT` | — | `Production` en la imagen. Fuera de producción se publican `/openapi/v1.json` y `/docs` (Scalar). |
| `Documentacion__Habilitada` | no | `true` publica `/docs` (Scalar), `/openapi/v1.json` y la raíz `/` → `/docs` también en producción (activo en `render.yaml`, se ve en `https://api.rutarola.com/docs`). Solo describe los endpoints: cada uno sigue pidiendo token y permiso; en Scalar se usa "Authorize" con el `accessToken` de `POST /api/v1/auth/login`. |
| `PORT` | — | Puerto HTTP (8080 en la imagen). |
| `Cors__Origenes` | — | Orígenes permitidos separados por comas. Por defecto `http://localhost:4200,https://app.rutarola.com`. La app Android usa el mismo origen `https://app.rutarola.com` (`server.hostname` de Capacitor). |
| `Seed__Admin__Password` | para crear el admin | Clave del admin demo. Sin ella no se crea. Nunca se sobrescribe la de un usuario existente. |
| `Seed__Admin__Usuario`, `Seed__Admin__Email` | — | Por defecto `admin` / `admin@rutarola.com`. |
| `Seed__SuperAdmin__Password` | — | Si se define, se crea `superadmin` (plataforma, sin empresa). |
| `Seed__Empresa__Nombre`, `Seed__Empresa__Nit` | — | Empresa demo (por defecto "RutaRola Demo", `900000001-1`). |
| `Seed__Demo__Habilitado`, `Seed__Demo__Password` | — | Datos de ejemplo (ficticios) y clave de sus usuarios. En Production se ignoran salvo con `Seed__Demo__PermitirEnProduccion=true`, que es solo para un despliegue de **demostración** (`render.yaml`); nunca con datos de clientes. |
| `BaseDatos__MigrarAlIniciar` | — | `true` aplica migraciones y seed al arrancar. **Se ignora en Production.** |
| `Jwt__Clave` | sí | Clave HMAC para firmar los JWT, mínimo 32 caracteres (`openssl rand -base64 48`). El API no arranca sin ella. |
| `Jwt__MinutosAcceso`, `Jwt__DiasRefresh` | — | Vida del access token (15) y del refresh token (30 días). |
| `Jwt__SegundosGraciaRotacion` | — | Gracia (30 s) para dos renovaciones simultáneas del mismo refresh (p. ej. dos pestañas). |
| `Seguridad__IntentosAutenticacionPorMinuto` | — | Límite por IP para `/auth/login` y `/auth/refresh` (10). |
| `Procesos__Habilitado`, `Procesos__IntervaloMinutos` | — | Proceso de cobros y notificaciones (`true`, cada 15 min). Con varias instancias, habilitarlo en **una sola**. |
| `Mensajeria__Whatsapp` | — | `Deshabilitado` (por defecto: no se envía ni se registra nada), `Simulado` (desarrollo y demo: queda como entregado sin salir del servidor) o `Meta` (WhatsApp Cloud API: solo plantillas aprobadas). Si falta un ajuste de Meta, el canal queda deshabilitado y se registra un error. |
| `Whatsapp__Meta__IdTelefono`, `Whatsapp__Meta__IdCuenta` | con `Meta` | "Identificador del número de teléfono" y "de la cuenta de WhatsApp Business" (WhatsApp Manager › Configuración de la API). |
| `Whatsapp__Meta__Token` | con `Meta` | Token **permanente** de un usuario del sistema (Business Manager) con `whatsapp_business_messaging` y `whatsapp_business_management`. |
| `Whatsapp__Meta__SecretoApp`, `Whatsapp__Meta__TokenVerificacion` | webhook | Clave secreta de la app de Meta (firma `X-Hub-Signature-256`) y el texto de verificación que se escribe al registrar la URL del webhook. |
| `Whatsapp__Meta__VersionApi` | — | Versión del Graph API (`v23.0`). |
| `Mensajeria__Correo` | — | `Deshabilitado`, `Simulado`, `Brevo` (API HTTPS, la de producción: el plan gratis de Render bloquea los puertos SMTP) o `Smtp`. Si falta un ajuste del proveedor elegido, el canal queda deshabilitado y se registra un error. |
| `Correo__Remitente`, `Correo__NombreRemitente` | con correo real | Dirección verificada en el proveedor y nombre visible (`RutaRola`). |
| `Correo__Brevo__ApiKey` | con `Brevo` | Llave API de Brevo (SMTP & API › API Keys). |
| `Correo__Smtp__Servidor`, `__Puerto`, `__Usuario`, `__Clave`, `__Ssl` | con `Smtp` | Puerto 587 y STARTTLS por defecto. |
| `Soporte__CorreoEquipo` | — | Correo del equipo que recibe los tickets nuevos y las respuestas; vacío = todos los SuperAdmin activos. |
| `Soporte__UrlFrontend` | — | Base de los enlaces de los correos (`https://app.rutarola.com`). |
| `Wompi__LlavePublica`, `Wompi__SecretoIntegridad`, `Wompi__SecretoEventos` | para cobrar en línea | Llaves de Wompi (Desarrolladores). `pub_test_…` usa el sandbox, `pub_prod_…` producción. Sin llave pública o secreto de integridad, `POST /suscripcion/pagos` responde 422. |
| `Wompi__UrlRetorno` | — | Frontend al que vuelve el navegador después de pagar (`https://app.rutarola.com`); también para los pagos en línea de los acudientes. |
| `Cifrado__Clave` | para pagos de acudientes | 32 bytes en base64 (`openssl rand -base64 32`) con los que se cifran (AES-256-GCM) los secretos de Wompi de cada empresa. Sin ella no se pueden guardar (`cifradoDisponible: false`). **No cambiarla**: los secretos guardados dejarían de leerse y cada empresa tendría que escribirlos de nuevo (`secretosLegibles: false`). |
| `Gps__DiasRetencion` | — | Días que se conservan las ubicaciones GPS (30; `0` = siempre). El proceso del servidor borra las más antiguas de todas las empresas: son posiciones de un vehículo con menores. |

No se guardan secretos en el repo: en desarrollo `dotnet user-secrets` o `api/.env` (ignorado por git);
en el hosting, sus variables de entorno.

## Desplegar

**Producción actual: servidor propio** (VPS de Hostinger en EE. UU., nginx delante de la API, PostgreSQL en el
mismo servidor): API en `https://api.rutarola.com`, frontend en `https://app.rutarola.com`. Las variables de entorno
(CORS `https://app.rutarola.com`, secretos, `Soporte__UrlFrontend`) se configuran en ese servidor, nunca en el repo.
Coolify vuelve a desplegar solo cuando cambia `main`. La imagen arranca con `iniciar.sh`: aplica las migraciones y los
datos base (`migrar`, idempotente) y luego levanta el API; si la migración falla, el API no arranca y Coolify mantiene
la versión anterior. Lo de Render que sigue es **histórico** (ya no está en uso).

**Render (histórico; Blueprint `render.yaml` en la raíz del repo `rutarola-api`)**: PostgreSQL gratuito + servicio web Docker
(`api/Dockerfile`, contexto `api/`), health check `/health`, `Jwt__Clave` generada por Render y CORS para
`https://rutarola.netlify.app`. Al crear el Blueprint, Render pide los secretos `sync: false`
(`Seed__Admin__Password`, `Seed__SuperAdmin__Password`, `Seed__Demo__Password`). El plan gratuito no tiene
"pre-deploy command": el contenedor corre `migrar` (migraciones + seed, idempotente) y luego el API
(`dockerCommand: /app/iniciar-render.sh`; Render no interpreta comillas en ese campo, por eso es un script); con un plan pago, mover `migrar` a `preDeployCommand`. El servicio gratuito se duerme tras
15 min sin uso (el primer pedido tarda ~1 min) y su Postgres gratuito vence a los 30 días: para algo estable,
plan pago o Neon (`ConnectionStrings__RutaRola` = su URL).

Otro hosting:

1. Construir la imagen: `docker build -t rutarola-api ./api`.
2. **Migrar (paso explícito, antes de cada versión):**
   `docker run --rm -e ConnectionStrings__RutaRola="…" -e Seed__Admin__Password="…" rutarola-api migrar`
   (o el "pre-deploy command" `dotnet RutaRola.Api.dll migrar` del hosting). Es idempotente.
3. Arrancar el contenedor con las variables de entorno. Escucha en `$PORT`, confía en `X-Forwarded-For/Proto`
   del proxy del hosting y expone `GET /health` (200 si la BD responde, 503 si no) para el health check.
4. En el frontend: `src/environments/environment.ts` → `apiUrl = https://<api>/api/v1` y `usarApi: true`,
   y agregar el dominio de Netlify a `Cors__Origenes` si cambia. El frontend llama al API directo (no por un
   proxy de Netlify) porque el hub SignalR necesita WebSocket.

**Una sola instancia.** El proceso de cobros/notificaciones/retención (`Procesos__Habilitado`) y SignalR corren en
la instancia del API. Para escalar a varias: dejar `Procesos__Habilitado=true` en una sola y agregar un backplane
de SignalR (Redis con `AddStackExchangeRedis` o Azure SignalR Service); sin él, un aviso solo llega a los clientes
conectados a la instancia que lo generó.

## Autenticación y permisos

| Endpoint | Descripción |
|---|---|
| `POST /api/v1/auth/login` `{usuario, contrasena}` | `usuario` = usuario de ingreso **o** correo. Responde `{ sesion, tokens }`: `sesion` tiene la forma de `Sesion` del frontend (`rol` ADMINISTRADOR, CONDUCTOR, MONITORA, ACUDIENTE o SUPER_ADMIN; `empleadoId`/`acudienteId`; `empresa`; `permisos`). 401 `Usuario o contraseña incorrectos.`; 403 si el usuario, la empresa o la persona vinculada están inactivos. |
| `POST /api/v1/auth/refresh` `{refreshToken}` | Responde `tokens` nuevos; el refresh anterior deja de servir (rotación). Reusar uno ya rotado revoca todas las sesiones del usuario (posible robo). |
| `POST /api/v1/auth/logout` `{refreshToken?}` | Revoca ese refresh y la sesión del access token, si viene. Responde 204 y es idempotente. |
| `GET /api/v1/auth/me` | Sesión actual con los permisos vigentes. |
| `PUT /api/v1/auth/contrasena` `{actual, nueva}` | Cambia la contraseña propia (cualquier rol): 422 `La contraseña actual no es correcta.` o si es igual, 400 si la nueva tiene menos de 6. Revoca las demás sesiones del usuario (la actual sigue); la auditoría registra `(cambiada)`. 204. |

- **Access token:** JWT HS256 de 15 minutos con los claims `sub`, `sid` (sesión), `name`, `rol`, `id_empresa`, `id_empleado` / `id_acudiente` y un `permiso` por permiso.
  Si una política niega un token al que le falta un permiso que su rol SÍ tiene hoy (`Permisos.PorRol`, p. ej. un permiso
  agregado después de iniciar sesión), responde 401 `invalid_token` en vez de 403: el frontend renueva la sesión con los
  permisos actuales y reintenta.
  - Se envía como `Authorization: Bearer`.
  - Al cerrar sesión, el access token sigue vivo hasta que expira (máximo 15 min).
- **Refresh token:** 256 bits aleatorios. En `sesiones_usuario` se guarda solo su SHA-256, con IP, dispositivo y vencimiento.
- **Seguro por defecto:** todo endpoint exige sesión (fallback policy) salvo `[AllowAnonymous]`: login, refresh, logout, `/health` y la documentación.
  - Un 401 o 403 también llega como ProblemDetails con `mensaje`.
- **Permisos:** cada permiso de `Domain/Seguridad/Catalogo.cs` es una policy y se exige con `[RequierePermiso(Permisos.X)]`. Los permisos de cada rol están en `Permisos.PorRol`.
- **Plataforma:** el SuperAdmin (sin empresa) crea empresas con `POST /api/v1/empresas`, con su configuración por defecto y, opcionalmente, su primer `administrador`.
  - Cada empresa ve y edita la suya en `/api/v1/empresas/actual`.
  - Su configuración está en `GET/PUT /api/v1/configuracion/{clave}`: `finanzas.dia_limite_pago` (1–31), `alertas.dias_vencimiento` (1–120) `gps.acudientes_ven_ubicacion` (0/1, por defecto 1), `gps.acudientes_ven_antes_de_recoger` (0/1, por defecto 1: con la anterior activa, en la recogida el acudiente también ve la ubicación antes de que suba su estudiante; el portal trae `ubicacionAntesDeRecoger`) y `portal.acudientes_unen_cuentas` (0/1, por defecto 1: los acudientes pueden unir su cuenta con la de otra empresa). Con 0, el acudiente no ve la ubicación (403 en `gps/ultima` y en `Seguir`; ningún acudiente recibe `posicion`) y el portal trae `ubicacionEnVivo: false`; `RecorridoHoy.horaInicio` sigue llegando.
- **Mi cuenta:** `GET /api/v1/auth/perfil` → `{usuario, rol, nombre, editaNombre, correo, telefono, foto}` y `PUT /api/v1/auth/perfil {nombre, correo, telefono, foto}` → la sesión actualizada (`ServicioPerfil`, cualquier rol, el usuario sale del token). Administrador/SuperAdmin: fila de `usuarios` (nombre obligatorio, correo único → 409). Conductor, monitora y acudiente: su empleado o acudiente (teléfono obligatorio → 422; el nombre no cambia).
- **Cuentas unidas** (`Autenticacion/CuentasUnidas.cs`, `ServicioCuentasUnidas`, migración `CuentasUnidas`): tabla global `cuentas_unidas` (`id_grupo`, `id_usuario` único, cascada desde `usuarios`; filtro por la empresa del usuario, y las lecturas entre empresas solo en este servicio con `IgnoreQueryFilters` explícito). Solo acudientes (403 otros roles). `GET /auth/cuentas` → `[{idUsuario, usuario, nombre, idEmpresa, empresa, actual, disponible, motivo, estudiantes}]` (de las otras cuentas solo el nombre de la empresa y los nombres de los estudiantes activos del propio acudiente); `POST /auth/cuentas {usuario, contrasena}` (limitado por IP como el login; 422 credenciales incorrectas, misma empresa, no es acudiente, inactiva o una de las empresas tiene `portal.acudientes_unen_cuentas = 0`; 409 ya unida; si las dos tenían grupo, se juntan); `DELETE /auth/cuentas/{idUsuario}` (un grupo que queda con una sola cuenta desaparece); `POST /auth/cuentas/{idUsuario}/sesion` → `{sesion, tokens}` de esa empresa (`AbrirSesionUnidaAsync`, mismas validaciones de acceso que el login; el token lleva SU `id_empresa`, así que el aislamiento no cambia) y revoca la sesión actual.
- **Fotos:** columna `foto` (text, data URL) en `estudiantes`, `acudientes`, `empleados` y `usuarios` (migración `FotosYUbicacionAcudientes`). `Comun/Fotos.cs` valida JPG/PNG/WebP en base64 de hasta 400 000 caracteres (el frontend las reduce a 256 px); `""` = sin foto. Se devuelven en listados y detalle para el avatar de las tablas, y en la sesión (`imagen`). La auditoría nunca copia la imagen: anota `"foto": "(cambiada)"`.

## Catálogos (fase 3)

Todos con el contrato CRUD (ver Convenciones) y solo para el administrador de la empresa (`<modulo>.leer` / `<modulo>.gestionar`).

| Recurso | Filtros | Reglas (mismos mensajes que el modo local) |
|---|---|---|
| `/colegios` | `texto` (razón social, NIT), `estado`, `jornada` (colegios con algún curso activo en esa jornada; también en `/colegios/opciones`), `trayecto` + `horaDesde` + `horaHasta` (cursos que ENTRAN —RECOGIDA— o SALEN —ENTREGA— en esa franja, con `jornada` opcional; para rutas por horario) | NIT único por empresa sin contar el dígito de verificación (409); cursos por **grado + jornada** (`colegios_cursos.jornada`; único por colegio, grado y jornada; salida posterior a la entrada); el grado del estudiante debe ser un curso activo de su colegio **en su jornada** (422); no se elimina con estudiantes o rutas. |
| `/vehiculos` | `texto` (placa, interno, marca, línea), `tipo`, `estado` | Placa (`ABC123`, se normaliza) y número interno únicos (409); los cuatro vencimientos son filas de `documentos_vehiculo`; no se elimina con asignaciones. |
| `/empleados` | `texto` (nombre, documento), `tipoEmpleado`, `estado` | Documento único; licencia obligatoria para conductores; contrato adjunto; credenciales; no se elimina con asignaciones. |
| `/acudientes` | `texto`, `estado` | Documento único; credenciales del portal; no se elimina con estudiantes a cargo o facturas. |
| `/estudiantes` | `texto`, `acudienteId`, `colegioId`, `grado`, `estado`, `jornada`, `trayecto` + `horaDesde` + `horaHasta` (su curso entra/sale del colegio en la franja) | Documento único; colegio y acudiente de la empresa (404); el grado debe ser un curso activo del colegio (422); `acudienteId` es el principal de `estudiantes_acudientes`; no se elimina si está en una ruta o tiene facturas. |
| `GET /conductores` | `texto`, `licencia` (VIGENTE, POR_VENCER, VENCIDA), `asignacion` (CON, SIN), `estado` | Solo lectura: empleados conductores + estado de la licencia (30 días) + asignación activa. |

## Operación (fase 4)

| Recurso | Filtros | Reglas |
|---|---|---|
| `/rutas` | `texto` (código, nombre, sector), `colegioId` (rutas que lo incluyen), `jornada`, `estado`, `estudianteId` | **Código consecutivo del servidor** (`R-01`, `R-02`…; el del cuerpo se ignora y no se edita; índice único → 409, reintentar); **uno o varios colegios** `colegioIds` (tabla `rutas_colegios`, con `orden`; 1–20, sin repetir; `colegioId` del cuerpo se acepta por compatibilidad y la respuesta trae `colegioId` = el primero); cada colegio nuevo debe tener cursos activos en la jornada (422); `estudianteIds` en orden de recogida (`rutas_estudiantes.orden_recogida`), de los colegios **y la jornada** de la ruta (422) y sin otra ruta activa **que haga el mismo trayecto** (422); **`trayecto`** `AMBOS` (ida y regreso, columna `trayecto` null, jornada obligatoria) | `RECOGIDA` | `ENTREGA` (ruta por horario: `horaDesde`/`horaHasta` `HH:mm` obligatorias, columnas `hora_desde`/`hora_hasta`; `jornada` opcional, `""` = varias; colegios con cursos y estudiantes cuyo curso entra/sale en la franja, si no 422; su orden es el de ese trayecto) — `ReglasRuta`, migración `RutasPorTrayectoYHorario`; lo que ya estaba se conserva mientras no cambien trayecto, jornada ni franja; el filtro `jornada` también trae las rutas por horario sin jornada; no se elimina con asignaciones. Si al editar cambia el orden, `ServicioRutas.DespuesDeGuardarAsync` (gancho de `ServicioCrud`) llama `ServicioRecorridos.AplicarOrdenDeRutaAsync`: reordena las paradas pendientes de los recorridos EN_CURSO de la ruta (inverso en ENTREGA), deja `ordenActualizado` con `empleadoId` `""` y "{nombre} (administrador)" y avisa por el hub. |
| `/asignaciones` | `rutaId`, `vehiculoId`, `empleadoId` (conductor o monitora), `estado` | `fechaFin`, `monitoraId`, `horaInicio` y `horaFin` vacíos = sin fin / sin monitora / toda la jornada (columnas `hora_inicio`/`hora_fin`; las dos o ninguna, fin > inicio). Si queda activa: ruta, vehículo y personal activos; tipo de empleado correcto; capacidad; licencia y documentos sin vencer (422). **Sin cruces** (409): dos asignaciones activas de la misma ruta, o del mismo vehículo, conductor o monitora, se cruzan si se tocan en fechas Y en horario (`ReglasAsignacion.HorarioSeCruza`: con horas en ambas se comparan; si una no tiene, ocupa la jornada). La del momento es `ReglasAsignacion.Vigente` (turno en curso, el siguiente o el primero). **`trayecto`** `AMBOS` (por defecto) | `RECOGIDA` | `ENTREGA` (columna `asignaciones_ruta.trayecto`, null = los dos; en una ruta por horario se guarda el de la ruta): recogida y entrega no se cruzan; sin horario propio cuenta la franja de la ruta (si llega vacío en una ruta por horario se guarda su franja); con un solo trayecto el horario es obligatorio (422). `GET /recorridos/del-dia` trae `trayectos` (lo que cubre) y `descripcion`; `POST /recorridos` con otro trayecto → 422; la entrega de una ruta de ENTREGA no va al revés y trae como ausente a quien quedó NO_ASISTE en la recogida de cualquier ruta del día. No se elimina con recorridos. |

**Recorridos** (`/recorridos`, tablas `viajes_ruta` / `paradas_viaje` / `eventos`). El empleado sale del token:

| Petición | Permiso | Respuesta |
|---|---|---|
| `GET /recorridos/del-dia?fecha=` | `recorridos.operar` | Asignaciones activas y vigentes del empleado (conductor o monitora) con ruta activa, su compañero y los recorridos de la fecha. |
| `POST /recorridos {asignacionId, trayecto}` | `recorridos.operar` | 201 con el snapshot (ruta, colegio, vehículo, personal y estudiantes activos con su acudiente principal; ENTREGA al revés, y en ella AUSENTE + `NO_ASISTE` quien en la recogida de hoy quedó "No asiste hoy"). 200 con el existente si el compañero ya lo inició. 409 si otro trayecto está EN_CURSO; 422 si la ruta no es suya hoy o no tiene estudiantes activos. |
| `PATCH /recorridos/{id}/paradas {estudianteIds, estado, motivoAusencia?}` | `recorridos.operar` | Transiciones PENDIENTE → A_BORDO/AUSENTE, A_BORDO → ENTREGADO/PENDIENTE, ENTREGADO → A_BORDO, AUSENTE → PENDIENTE, con hora (422 si no se permite o ya finalizó). `motivoAusencia` solo con AUSENTE (400 si no): `NO_ASISTE` (no va al colegio; solo en la recogida, 422 en la entrega) o `POR_SU_CUENTA` (sí asiste, no viaja en ese trayecto); marcar AUSENTE a quien ya lo está corrige el motivo. Las paradas lo devuelven como `""` cuando no hay. |
| `PUT /recorridos/{id}/orden {estudianteIds}` | `recorridos.operar` | Solo la monitora (o el conductor sin monitora, 403); la lista debe ser EXACTAMENTE las paradas por visitar (409). Guarda `ordenActualizado`. |
| `GET /recorridos/{id}/fotos` | `recorridos.leer` / `recorridos.operar` | Fotos de los estudiantes del recorrido `[{estudianteId, foto}]` (solo los que tienen). Mismo acceso que `GET /recorridos/{id}`: el admin cualquiera de su empresa, el personal solo los suyos (403); el acudiente no (403). Se pide una vez por pantalla. |
| `POST /recorridos/{id}/finalizar {observaciones}` | `recorridos.operar` | 422 si queda alguien a bordo o pendiente. |
| `GET /recorridos/{id}` | `recorridos.leer` o `.operar` | El administrador ve cualquiera de su empresa; el empleado solo los suyos (403). |
| `GET /recorridos?texto&desde&hasta&rutaId&trayecto&estado&novedad` | `recorridos.leer` | Historial paginado, del más reciente al más antiguo; `novedad` = AUSENCIAS u OBSERVACIONES. |

Cada cambio actualiza `fechaActualizacion` (el compañero sincroniza comparándola) y registra un evento
(INICIO, CAMBIO_PARADA, REORDEN, FINALIZACION). El índice único (asignación, fecha, trayecto) evita dos
recorridos iguales si ambos inician a la vez: el segundo recibe el existente. Solo puede haber uno EN_CURSO
por asignación **y fecha** (migración `Fase5EnCursoPorFecha`): uno que quedó abierto otro día no bloquea el de hoy.

## GPS y tiempo real (fase 5)

| Petición | Quién | Respuesta |
|---|---|---|
| `POST /recorridos/{id}/gps {posiciones:[{latitud, longitud, velocidad?, rumbo?, fecha}]}` | Conductor o monitora del recorrido (`gps.reportar`) | `{recibidas, descartadas, ultima}`. Máximo 500 por lote; latitud −90…90, longitud −180…180, velocidad 0…300 km/h, rumbo 0…360. Reportan los DOS teléfonos (conductor y monitora) para que la ubicación siga al día si uno se apaga: se descarta la lectura a menos de 4 s de otra ya guardada del recorrido (`SeparacionMinima`; incluye las repetidas) y las que caen fuera de inicio − 5 min … fin + 5 min (un lote sin señal llega bien después de finalizar). También descarta los **saltos imposibles** (`ReglasGps.SaltoImposible`: más de 150 km/h y ≥ 100 m respecto a la lectura anterior del recorrido de hasta 2 min antes, de cualquiera de los dos teléfonos), para que el mapa no muestre el vehículo "teletransportado". `fecha` en ISO UTC. |
| `GET /recorridos/{id}/gps/ultima` | Administrador, personal del recorrido o acudiente de uno de sus estudiantes | Última posición, o 204. El acudiente solo mientras el recorrido está EN_CURSO **y alguno de sus estudiantes va en camino**: A_BORDO, o PENDIENTE en la RECOGIDA (la ruta va por él) si la empresa lo permite (`gps.acudientes_ven_antes_de_recoger`, por defecto 1; con 0 solo A_BORDO); en la ENTREGA solo desde que sube (entregado, ausente o aún sin subir en la entrega → 204, aunque el recorrido siga hacia otro colegio) y si la empresa comparte la ubicación (`gps.acudientes_ven_ubicacion` = 1; si no, 403). |
| `GET /recorridos/{id}/gps?desde=` | Administrador o personal | Trayecto en orden (máx. 5000 puntos); `desde` trae solo lo nuevo. |
| `GET /recorridos/en-curso` | Administrador (`recorridos.leer`) | Recorridos EN_CURSO con conteo de paradas y última posición (mapa). |

**Hub SignalR** `/hubs/recorridos` (protocolo JSON; el token va en `?access_token=` porque el WebSocket del
navegador no envía encabezados, solo se lee en `/hubs` y los logs no registran la query string):
`Seguir(recorridoId)` (mismo acceso que `gps/ultima`; el acudiente entra a `recorrido:{id}:acudiente:{acudienteId}` y las posiciones solo van a los grupos de los acudientes con estudiantes aún en camino, `AcudientesEnCaminoAsync`), `Dejar(recorridoId)`, `SeguirEmpresa()` (administrador).
Eventos: `posicion` (`PosicionDto`, a quien sigue el recorrido solo mientras está EN_CURSO, y siempre a la empresa)
y `recorridoActualizado {recorridoId, fechaActualizacion, estado}`. Este último llega también SIN `Seguir`: cada
conexión entra al conectarse a su grupo de empleado (`id_empleado`) y de acudiente (`id_acudiente`), y el aviso va
al conductor, la monitora y los acudientes de los estudiantes del recorrido (rutas del día y portal se refrescan
solos; un cliente puede recibirlo dos veces). `Seguir` rechaza al acudiente si el recorrido ya no está en curso.
Los envía `IAvisosRecorrido` (`Api/TiempoReal`), que nunca hace fallar la petición. Con varias instancias del API
hace falta un backplane (ver **Desplegar**).

**Retención:** las lecturas de `gps_vehiculos` con más de `Gps:DiasRetencion` días (30) se borran en cada vuelta
del proceso del servidor (`ProcesoComunicacion`, modo sistema, todas las empresas).

**Parámetros de la empresa** (`ParametrosEmpresa`, scoped, lee `configuracion_sistema` una vez por petición y usa el
valor por defecto si falta o está fuera de rango): `finanzas.dia_limite_pago` (5) para la fecha límite de las cuotas
sin programación (reportes, portal, tablero, notificaciones) y `alertas.dias_vencimiento` (30) para documentos y
licencias por vencer (conductores, tablero, notificaciones).

## Convenciones

- **Rutas:** `/api/v1/<recurso-en-plural-y-en-español>` en minúsculas (`/api/v1/estudiantes`,
  `/api/v1/rutas/{id}/estudiantes`, `/api/v1/recorridos/{id}/paradas`). `GET /health` va fuera de la versión.
- **Contrato del frontend:** cada `RutaRolaApp/src/app/**/<plural>-http.ts` documenta el recurso, los filtros y
  las reglas 409/422. El API los respeta para que el frontend pase a modo HTTP cambiando solo
  `core/repositorios.ts`.
  - CRUD: `GET /x?filtros&pagina&tamano` → `{ items, total, pagina, tamano }`, `GET /x/{id}`, `POST` (201),
    `PUT /x/{id}`, `DELETE /x/{id}` (204), `GET /x/opciones?filtros` → `[{ id, nombre }]` y
    `GET /x/{id}/motivo-no-eliminar` → `{ motivo }` (null si se puede eliminar).
  - Se implementa con `ServicioCrud<TEntidad, TDto, TSolicitud, TFiltros>` (Application/Comun/Crud.cs: filtrar,
    ordenar, mapear, `AplicarAsync` con las reglas, `MotivoNoEliminarAsync`) y `ControladorCrud` en el API. Los
    permisos se declaran con `[PermisosCrud(Permisos.XLeer, Permisos.XGestionar)]` (GET → leer; POST/PUT/DELETE → gestionar).
  - `tamano` acepta números enormes (el frontend pide `Number.MAX_SAFE_INTEGER` para "todo") y se acota a 1000.
- **DTOs siempre:** nunca se devuelve una entidad de EF. Los nombres de los DTOs son los del frontend
  (`acudienteId`, `valorContratacion`, `vencimientoSoat`…), aunque la columna se llame distinto.
- **JSON:** camelCase; enums como texto `UPPER_SNAKE` (`EN_CURSO`, `A_BORDO`); fechas `YYYY-MM-DD`; horas `HH:mm`;
  periodos `YYYY-MM`; booleanos de estado como `"ACTIVO"`/`"INACTIVO"`; ids UUID como texto.
  - Como los formularios del frontend, los textos opcionales vacíos van como `""` (no `null`) en ambos sentidos, y
    una fecha opcional vacía es `""` (`ConvertidorFechaOpcional`).
- **Adjuntos** (contrato del empleado…): `{ nombre, tipo, tamano, url }`. Al guardar, `url` en data URL (base64)
  reemplaza el archivo; otra `url` lo conserva; `null` lo quita. Solo PDF o imagen, máximo 2 MB, en `archivos.contenido`.
  Los listados devuelven `url` vacía; el detalle (`GET /x/{id}`) trae el data URL.
- **Credenciales de empleados y acudientes:** `usuario` + `contrasena` crean o actualizan su fila de `usuarios` (rol
  Conductor/Monitora según `tipoEmpleado`, o Acudiente). El usuario es único en todo el sistema (también frente a
  correos de ingreso) → 409 `El usuario "x" ya está en uso. Elige otro.`; la contraseña es obligatoria al crear,
  vacía al editar = se conserva, nunca se devuelve y cambiarla cierra las sesiones abiertas. Eliminar a la persona
  libera el usuario.
- **Búsquedas por texto:** sin tildes ni mayúsculas, como `normalizar()` del frontend.
  - Se escriben `FuncionesBd.SinTildes(columna).Contains(Busqueda.Normalizar(texto))`.
  - En SQL es la función `f_sin_tildes` (extensión `unaccent`, creada en la migración `Fase2Autenticacion`).
- **Validación:** un `AbstractValidator<T>` por solicitud. Lo aplica `FiltroValidacion` a todo argumento de una acción; no hace falta llamarlo a mano.
  - `WithMessage` va justo después de la regla a la que aplica.
- **Errores:** ProblemDetails (`application/problem+json`) con `mensaje` en español (el frontend lo muestra tal
  cual), `traceId` y `errores` por campo en las validaciones.
  - 400: validación (FluentValidation).
  - 404: no existe, o es de otra empresa.
  - 409: duplicado, en uso o concurrencia.
  - 422: regla de negocio.
  - 401/403: sin sesión o sin permiso.
- **Base de datos:**
  - snake_case (EFCore.NamingConventions), tablas en plural, PK `id_<entidad>` (UUID v7; `gps_vehiculos`,
    `auditoria` y `eventos` usan bigint identity), FK `id_<padre>` siempre con índice.
  - Dinero `numeric(14,2)`, coordenadas `numeric(9,6)`, fechas y horas en `timestamptz` UTC.
  - Enums como texto `UPPER_SNAKE`; sin cascada por defecto (solo en hijos de composición).
- **Multiempresa:**
  - Toda entidad con `IdEmpresa` implementa `IEntidadEmpresa`. Las hijas (cursos, paradas, detalle…) se filtran por su padre.
  - `RutaRolaDbContext` aplica el query filter `"Empresa"` con la empresa del token. Sin empresa no se ve nada.
  - Al guardar asigna la empresa del token a lo nuevo y rechaza (403) cambios sobre registros de otra empresa.
  - `UsarModoSistema()` solo para el seed y los procesos del servidor.
  - **Ojo:** el filtro no impide *referenciar* un id ajeno. Al recibir un id de otra entidad (`colegioId`…),
    el servicio debe buscarlo con el filtro activo y responder 404 si no aparece.
- **Borrado:** `DELETE` elimina físicamente solo si nada referencia el registro. Si está en uso responde 409
  con `{mensaje}`, y el frontend sugiere marcarlo Inactivo (que es el borrado lógico). Las notificaciones
  usan `eliminada` para no repetir un hecho ya notificado.
- **Seguridad:**
  - Roles base: SuperAdmin, AdminEmpresa (sale como `ADMINISTRADOR` en la sesión), Conductor, Monitora y Acudiente.
  - Permisos `modulo.accion` en `Domain/Seguridad/Catalogo.cs`; el seed los sincroniza.
  - Contraseñas con `PasswordHasher` de ASP.NET Core Identity.
  - Refresh tokens: solo su hash en `sesiones_usuario`.
  - El log de peticiones no registra query strings ni cuerpos (datos de menores).
  - **Bloqueo por usuario** (`Autenticacion/IntentosFallidos.cs`): 8 contraseñas equivocadas para el mismo usuario en 15 min lo bloquean 15 min aunque luego acierte (también al unir cuentas); cuenta el texto escrito, exista o no, para no revelar qué usuarios existen. Se suma al límite por IP.
  - **Encabezados de seguridad** (`Api/Seguridad/EncabezadosSeguridad.cs`) en todas las respuestas: `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, `Permissions-Policy`, `Cross-Origin-Opener-Policy`, CSP `default-src 'none'` (salvo `/docs` y `/openapi`) y HSTS fuera de Development; Kestrel no envía `Server`.
  - **Sin SQL armado a mano**: todas las consultas van por EF Core (parámetros). `Seguridad/AtaquesTests` prueba inyección SQL en búsquedas de todos los módulos, login, ids y textos guardados.
- **Auditoría:** `RutaRolaDbContext` registra en `auditoria` cada creación, cambio y eliminación de estudiantes
  (y su vínculo con acudientes), acudientes, empleados, usuarios, pagos y facturas: empresa, usuario, IP, valores
  anteriores y nuevos (solo los campos que cambiaron) en jsonb. Nunca guarda el hash de la contraseña (solo
  `"contrasena": "(cambiada)"`) ni el contenido de archivos; los cambios que solo tocan `ultimo_login` no se registran.

## Finanzas (fase 6)

| Recurso | Filtros | Reglas |
|---|---|---|
| `/facturas` (tabla `facturas` + `facturas_detalle`) | `texto`, `acudienteId`, `estudianteId`, `estado` | `numero` FAC-0001 del servidor. `valorContratacion` = valor **mensual** entre `periodoInicio` y `periodoFin` (`YYYY-MM`); el detalle tiene una línea por **mes que se cobra** y `valorTotal`. El estudiante debe ser del acudiente (422); sin facturas vigentes que se crucen para el mismo estudiante (409). Snapshot de nombres. No se elimina con recibos o programación (anularla = INACTIVO). `periodoRetiro`/`motivoRetiro` (`''` = sin retiro), `cotizacionId`/`numeroCotizacion` si salió de una cotización. |
| Facturas **esporádicas** (migración `FacturasEsporadicasYMora`) | `tipo` `MENSUAL` (por defecto) / `ESPORADICA` | Esporádica: `fechaInicio`/`fechaFin` (`YYYY-MM-DD`, 1–62 días, 400), `trayecto` `""`/RECOGIDA/ENTREGA, `pagoAnticipado`; un solo cobro (`valorContratacion` = total, columnas `esporadica`, `fecha_servicio_inicio/fin`, `trayecto_servicio`, `pago_anticipado`), `periodoInicio` = `periodoFin` = mes de inicio. Vence (`Cobro.FechaLimite(Factura…)`) el primer día si se paga antes o el último si no. 409 si cruza días y trayecto con otra esporádica vigente del estudiante (con la mensual sí convive). |
| `GET /estudiantes/condiciones?fecha=` | `estudiantes.leer` | `ServicioHabilitacion` / `ReglasHabilitacion` (`Finanzas/Habilitacion.cs`): `{fecha, modo, estudiantes: [{estudianteId, inhabilitado, motivo MORA/PAGO_ANTICIPADO, detalle, esporadico, periodos}]}`. Parámetro `operacion.estudiantes_en_mora` (0 nada, 1 inhabilitar y no recoger, 2 recoger con alerta). Rutas: 422 al AGREGAR un inhabilitado. Recorridos: no entran los esporádicos fuera de sus días/trayecto ni los inhabilitados (salvo modo 2, con `paradas_viaje.inhabilitado_pago`); `del-dia` y `GET /cronograma/dia` cuentan solo a quienes viajan ese día. |
| `GET /facturas/{id}/cuotas?sinRecibo=` | `facturas.leer` | Estado de cuenta `[{periodo, valor, pagado, saldo, fechaLimite, estado PAGADA/VENCIDA/PENDIENTE/PROGRAMADA}]` de los meses que se cobran; `sinRecibo` excluye un recibo (al editarlo). |
| `PUT /facturas/{id}/retiro {periodoRetiro, motivo}` | `facturas.gestionar` | **Retiro**: desde `periodoRetiro` la factura deja de cobrar (detalle, cuotas, reportes, mora, recordatorios, portal, tablero). Entre el 2.º mes y `periodoFin`, factura vigente y sin pagos desde ese mes (422); motivo obligatorio ≤ 300; `periodoRetiro: ""` lo quita. Inactivar un estudiante o acudiente lo registra solo (`ServicioFacturas.RetirarAsync`: desde el mes siguiente a hoy o al último pagado). |
| `/recibos` (tabla `pagos` + `pagos_detalle`) | `texto`, `facturaId`, `medioPago`, `estado`, `desde`, `hasta` | `numero` REC-0001. Factura vigente; fecha de pago no futura. `aplicacion` MESES (`periodos` = uno o varios meses que se cobran y no están pagados; 422/409) o SALDO (abono a los meses más antiguos con saldo). `ReglasCuotas.Distribuir` reparte el valor del más antiguo al más reciente: completa meses y el resto queda como **abono** del siguiente; `pagos_detalle` guarda lo aplicado a cada mes (`meses` en el DTO). Un mes está pagado solo si lo aplicado por recibos vigentes cubre su valor; si no, queda pendiente con su saldo. 422 si el valor supera el saldo elegido. Snapshot de la factura. Anular = INACTIVO (deja de contar). Los recibos anteriores sin detalle cuentan su valor en su `periodo` (la migración `FinanzasAbonosRetirosYCotizaciones` copia una línea por recibo). |
| `/cotizaciones` (+ `cotizaciones_estudiantes`) | `texto`, `estado`, `desde`, `hasta` | `numero` COT-0001. Cada estudiante con **su colegio** (`id_colegio` o `nombre_colegio` escrito; los registrados toman el de su registro) y **su valor mensual** (`valor` > 0). `periodoInicio`–`periodoFin` (fin ≥ inicio, 422): `valorMensual` = suma, `meses`, `valorTotal` = mensual × meses. Registrados: nombres y teléfono salen del acudiente y estudiantes de la empresa (404 si no existen). Estados PENDIENTE/APROBADA/RECHAZADA. Facturada (`facturas` no vacío): 409 al modificarla y no se elimina. |
| `POST /cotizaciones/{id}/facturar {fechaEmision?, concepto}` | `cotizaciones.gestionar` + `facturas.gestionar` | En una transacción la aprueba y crea **una factura vigente por estudiante** (su valor, los meses de la cotización, `id_cotizacion`, `fecha_facturacion`) con las reglas de facturas; 422 si no es de acudiente y estudiantes registrados; 409 si ya se facturó. → `{cotizacion, facturas}`. El envío por WhatsApp/correo lo hace el navegador (`wa.me` / `mailto`) mientras el correo real está en pausa. |
| `/programaciones` (+ `plantillas_mensaje`, `plantillas_mensaje_archivos`) | `texto`, `facturaId`, `estado` | Una por factura (409); activa = al menos un canal; por canal habilitado exactamente una plantilla EN_USO (422). Las plantillas se sincronizan por `id` (sin id = nueva); adjuntos PDF/imagen ≤ 2 MB. `GET /{id}/envios` y `GET /envios/conteo?ids=` leen `envios_programacion` (los crea el proceso de cobro, fase 7). |

| Petición | Permiso | Respuesta |
|---|---|---|
| `GET /reportes/ingresos?desde&hasta&medioPago` | `reportes.leer` | Recibos vigentes por mes de pago y por medio, con total, cantidad y promedio. |
| `GET /reportes/facturas-pendientes?texto&acudienteId&situacion` | `reportes.leer` | Cuotas (meses hasta el actual de facturas vigentes sin recibo vigente) con fecha límite (día de la programación o el 5) y `diasMora`; `situacion` VENCIDAS/POR_VENCER. |
| `GET /reportes/morosos?texto&diasMinimos` | `reportes.leer` | Acudientes con cuotas vencidas: estudiantes, facturas, valor adeudado y mora máxima. |
| `GET /tablero` | `tablero.leer` | Indicadores, "Requiere atención", agenda de 30 días, últimos pagos y gráficas, con las reglas de `calcular-tablero.ts`. |

El índice `ix_plantillas_mensaje_en_uso` (programación, canal, estado) **no es único**: al cambiar cuál plantilla
está EN USO, EF actualiza las filas una por una y un índice único fallaría a mitad del cambio; la regla la valida el
servicio. Los consecutivos se calculan con el mayor número existente: dos altas simultáneas chocan con el índice
único y la segunda recibe 409 (reintentar).

Las reglas de las cuotas viven en `Application/Finanzas/Cuotas.cs` (`ReglasCuotas`: `MesesCobrables`, `Cuotas`,
`Distribuir`, `PagosAsync`), iguales a `finanzas/cuotas.ts` del frontend, y las usan recibos, reportes
(pendientes/morosos con `valorMes`, `abonado` y `valor` = saldo), cobros, cronograma, portal (`abonado`, `saldo`),
tablero (recaudo por lo aplicado a cada mes) y notificaciones (no avisa fin de contrato si hay retiro).

## Pagos en línea de los acudientes (migración `PagosEnLineaAcudientes`)

Cada empresa conecta **su propia cuenta de Wompi**; el dinero llega directo a ella (RutaRola nunca lo recibe). Función
de plan `PAGOS_EN_LINEA` (Esencial, Profesional, Empresarial).

| Petición | Permiso | Respuesta |
|---|---|---|
| `GET /configuracion/pagos-en-linea` | `configuracion.gestionar` | `PasarelaPagoDto {llavePublica, ambiente PRUEBAS\|PRODUCCION\|"", tieneSecretoIntegridad, tieneSecretoEventos, nombreComercio, estado, empresaId, cifradoDisponible, secretosLegibles}`. Los secretos **nunca** se devuelven. |
| `PUT /configuracion/pagos-en-linea {llavePublica, secretoIntegridad, secretoEventos, estado}` | ídem + plan (`[RequiereFuncionPlan(PagosEnLinea)]`) | Secretos vacíos = conservar. 400 formato (`pub_(test\|prod)_…`, `(test\|prod)_integrity_…`, `(test\|prod)_events_…`); 422 si Wompi no reconoce la llave (`GET /merchants/{llave}` → `nombreComercio`), si un secreto es de otro ambiente, si cambia el ambiente sin escribir los dos secretos, si se activa sin ellos o sin `Cifrado__Clave`. Tabla `pasarelas_pago` (una por empresa, secretos cifrados `v1:` AES-256-GCM con `CifradoSecretos`). |
| `GET /pagos-en-linea?texto&estado&desde&hasta&pagina&tamano` | `pagos.leer` | `ListaPaginada<PagoEnLineaDto>`, más recientes primero; `estado=SIN_APLICAR` = aprobados sin recibo. |
| `POST /portal/pagos {facturaId, periodos[]}` | acudiente + plan | El servidor calcula el valor (saldo de esos meses, ≤ 24), crea el `PagoEnLinea` PENDIENTE (referencia `RRA-…`) y devuelve `{referencia, url, valor}` con la URL firmada del checkout de Wompi **de la empresa** (redirige a `{Wompi__UrlRetorno}/#/portal/pagos?pago=<ref>`). 404 factura de otro acudiente; 422 empresa sin pasarela activa, factura anulada o mes sin saldo. |
| `POST /portal/pagos/{referencia}/verificacion {idTransaccion}` | acudiente dueño | Consulta la transacción en Wompi con la llave de la empresa y la aplica si se aprobó → `PagoEnLineaDto`. 404 pago ajeno. |
| `POST /pagos/wompi/eventos/{idEmpresa}` | anónimo | URL de eventos que cada empresa registra en su panel. Firma con **su** secreto de eventos (401 si no cuadra o no tiene pasarela); valor y moneda deben coincidir. |

Al aprobarse, `ServicioPagosEnLinea` reclama el pago de forma atómica (`FechaAplicacion` nula → ahora, con
`ExecuteUpdate`) para que webhook y verificación no creen dos recibos, y crea el recibo con `ServicioRecibos.CrearAsync`
(medio `PAGO_EN_LINEA`, referencia = id de la transacción): primero `MESES` con los meses elegidos y, si alguno ya se
pagó por otro lado, `SALDO` (abono a los más antiguos). Si tampoco hay saldo, queda APROBADO sin recibo con `detalle` y
la campana avisa (`pago-en-linea-sin-aplicar:{id}`, CRITICA). Una factura con pagos en línea y un recibo creado por uno
no se eliminan (409; se anulan). Tabla `pagos_en_linea` (referencia única, snapshots de factura/acudiente/estudiante,
periodos, valor en centavos, estado PENDIENTE/APROBADO/RECHAZADO/ANULADO/ERROR, ambiente, transacción, método,
`id_recibo`, `fecha_aplicacion`, `detalle`). `GET /portal` devuelve `pagosEnLinea` (plan + pasarela activa).

## Vehículos: novedades y gastos (migración `NovedadesYGastosVehiculo`)

| Petición | Permiso | Respuesta |
|---|---|---|
| `GET /novedades-vehiculo?vehiculoId&estado&tipo&abiertas`, `GET …/{id}`, `POST`, `PUT …/{id}/estado {estado, respuesta}` | `vehiculos.leer` / `vehiculos.gestionar` | Tabla `novedades_vehiculo`. Máx. 200, abiertas y graves primero; detalle con el archivo. PENDIENTE → EN_PROCESO → RESUELTA (exige respuesta, 400). |
| `GET /novedades-vehiculo/mis-vehiculos`, `GET …/mias`, `GET …/mias/{id}`, `POST …/mias` | `novedades.reportar` (conductor/monitora) | Vehículos de sus asignaciones vigentes o próximas (422 otro). Tipo AVERIA/DANO/LLANTAS/MANTENIMIENTO/LIMPIEZA/DOCUMENTOS/OTRO, gravedad BAJA/MEDIA/ALTA, descripción ≥ 10, archivo PDF/imagen ≤ 2 MB. Las nuevas llegan a la campana de los administradores (CRITICA si ALTA). |
| `/gastos` (CRUD) + `GET /gastos/resumen?<filtros>` | `gastos.leer` / `gastos.gestionar` | Tabla `gastos` (+ `tipo`, `cantidad` = galones, `kilometraje`, `proveedor`, `referencia`, `id_archivo`). Filtros `vehiculoId`, `tipo`, `desde`, `hasta`, `texto`; más recientes primero. 400 sin vehículo/tipo/fecha, valor ≤ 0, combustible sin galones; 422 fecha futura; 404 vehículo ajeno. `ResumenGastos` (`ReglasGastos.Resumir` = `resumirGastos`): totales por tipo y vehículo, promedio mensual, km recorridos, costo/km, km/galón. Un vehículo con gastos no se elimina (409). |

## Comunicación (fase 7)

| Petición | Permiso | Respuesta |
|---|---|---|
| `GET /notificaciones?bandeja&texto&categoria&nivel&lectura&pagina&tamano` | `notificaciones.propias` | Las del usuario del token, de la más reciente a la más antigua. |
| `GET /notificaciones/resumen` | `notificaciones.propias` | `{noLeidas, criticas, recientes}` (6). Antes revisa si hay hechos nuevos en la empresa. |
| `PATCH /notificaciones/lectura {ids, leida}`, `PATCH /notificaciones/archivo {ids, archivada}`, `POST /notificaciones/leer-todas`, `POST /notificaciones/eliminar {ids}`, `DELETE /notificaciones?bandeja=` | `notificaciones.propias` | 204. Ids ajenos o inexistentes se ignoran; archivar también marca leída; eliminar y vaciar son lógicos (`eliminada`). |
| `GET /portal` | `portal.consultar` (acudiente) | Sus estudiantes (colegio, horario, ruta activa con asignación vigente, recorrido de hoy), estado de cuenta, recibos de sus facturas y sus cotizaciones. 403 para otros roles. |
| `GET /mensajes-whatsapp?texto&acudienteId&estado&desde&hasta` | `mensajes.leer` | Registro paginado de los WhatsApp enviados por el servidor. |

**Notificaciones.** `GeneradorNotificaciones` aplica las reglas de `generar-notificaciones.ts` (eventos de los
últimos 30 días y condiciones del día) para los administradores activos de la empresa. Cada hecho tiene una
`clave` única por usuario (`ix` usuario + clave): se notifica una sola vez aunque se elimine. Se genera al pedir
el resumen si hubo una escritura en la empresa desde la última revisión o pasó un minuto
(`RevisionNotificaciones`, por instancia), y en el proceso periódico.

**Proceso periódico** (`Api/Procesos/ProcesoComunicacion`, cada `Procesos:IntervaloMinutos`): para cada empresa
activa, en su propio scope con solo su `id_empresa`, envía los recordatorios de cobro y genera las notificaciones.
Recordatorio (`ServicioCobros`): programación activa de una factura vigente que cubre el mes en curso, cuota sin
recibo, hoy entre `fecha límite − días previos` y la fecha límite; un envío por canal habilitado y mes
(índice único `ix_envios_programacion_unico`, migración `Fase7Comunicacion`), con la plantilla EN USO y sus
variables (`{empresa}`, `{acudiente}`, `{estudiante}`, `{factura}`, `{mes}`, `{valor}`, `{fecha_limite}`). Sin teléfono o correo,
o si el proveedor falla, queda FALLIDO (no se reintenta ese mes; la campana lo avisa). Los WhatsApp quedan en
`mensajes_whatsapp`. Los logs nunca incluyen el texto ni el destinatario.

**Correo** (`CanalCorreoServidor`): `Mensajeria:Correo` = `Brevo` (`POST https://api.brevo.com/v3/smtp/email`) o
`Smtp` (System.Net.Mail). Nunca se registran el destinatario ni el texto.

**WhatsApp** (`CanalWhatsappServidor`, `Application/Comunicacion/WhatsappMeta.cs`): con `Mensajeria:Whatsapp` =
`Meta` envía por la WhatsApp Cloud API (`POST https://graph.facebook.com/{version}/{IdTelefono}/messages`) SOLO
plantillas aprobadas: la plantilla EN USO de la programación guarda `plantilla_meta` + `idioma_meta` (migración
`PlantillasWhatsappMeta`) y se envían sus parámetros **con nombre** (`parameter_name` = variable sin llaves) con los
valores del cobro. Un mensaje sin plantilla queda FALLIDO con "El mensaje en uso no tiene una plantilla aprobada…".
El número se normaliza a `57…` (`PlantillasWhatsapp.Telefono`). `GET /whatsapp/plantillas` (`programaciones.leer`)
lista las aprobadas de la cuenta (`GET /{IdCuenta}/message_templates`, en caché 5 min) y marca `compatible` = parámetros
con nombre y solo variables de RutaRola en el cuerpo. Webhook (`AllowAnonymous`), registrado en la app de Meta
(WhatsApp › Configuración, campo `messages`): `GET /api/v1/whatsapp/eventos` responde el `hub.challenge` si
`hub.verify_token` = `Whatsapp:Meta:TokenVerificacion`; `POST` verifica `X-Hub-Signature-256` (HMAC SHA256 con
`Whatsapp:Meta:SecretoApp`, 401 si no) y actualiza `mensajes_whatsapp.estado` por `id_externo` (índice) en modo
sistema: ENVIADO → ENTREGADO → LEIDO, FALLIDO con el motivo; nunca retrocede y no guarda textos entrantes.
**Pendiente:** avisos al acudiente de los eventos del recorrido (recogido, entregado, no asistió).

## Soporte (tickets)

| Petición | Permiso | Respuesta |
|---|---|---|
| `GET /soporte/tickets?estado&pagina&tamano`, `GET /soporte/tickets/{id}` | `soporte.solicitar` (AdminEmpresa) | Tickets de su empresa con historial público, reuniones y adjuntos (nunca notas internas). |
| `POST /soporte/tickets` | `soporte.solicitar` | 201. Consecutivo global `SOP-0001`; tipo, módulo, prioridad (no CRÍTICA), asunto 5–120, descripción 20–2000, ≤ 3 adjuntos de 1 MB. |
| `POST /soporte/tickets/{id}/comentarios`, `…/validacion {funciona, comentario}`, `…/confirmacion {calificacion 1–5}`, `…/reapertura`, `…/cancelacion` | `soporte.solicitar` | El ticket actualizado. Responder en ESPERANDO_CLIENTE lo devuelve a EN_REVISION. 422 si la acción no aplica al estado. |
| `GET /plataforma/tickets?texto&estado&empresaId&prioridad&tipo&responsableId&vencidos`, `GET …/resumen`, `GET …/responsables`, `GET …/{id}` | `soporte.gestionar` (SuperAdmin) | Bandeja de todas las empresas, tarjetas de resumen y detalle con notas internas. |
| `POST /plataforma/tickets/{id}/estado {estado, comentario}`, `…/respuestas {texto, interna, adjuntos}` (seguimiento: no cambia el estado), `PUT …/asignacion {responsableId, prioridad}`, `POST …/reuniones`, `PUT …/reuniones/{idReunion}` | `soporte.gestionar` | Transiciones de `ReglasTicket` (422 si no se permite o falta el comentario). Una reunión VIRTUAL exige enlace; REALIZADA exige acta. |
| `GET …/adjuntos/{idAdjunto}` (ambos lados) | igual que el ticket | El archivo. |

Tablas `tickets_soporte`, `eventos_ticket`, `reuniones_ticket`, `adjuntos_ticket` (en cascada desde el ticket,
filtradas por su empresa). Flujo: NUEVO → EN_REVISION → EN_PROCESO → EN_QA → EN_PRUEBAS → VALIDACION_CLIENTE →
RESUELTO → CERRADO, más ESPERANDO_CLIENTE, retrocesos, RECHAZADO y CANCELADO. ERROR y MEJORA solo se resuelven
desde VALIDACION_CLIENTE. La plataforma puede **terminar** (CERRADO) cualquier ticket abierto con un comentario de
justificación obligatorio (422 sin él), que la empresa ve en el historial y le llega como "Tu solicitud se cerró";
`ReglasTicket.DiasSinRespuesta` (15) marca los que llevan ese tiempo en ESPERANDO_CLIENTE. SLA desde la creación: crítica 8 h, alta 24 h, media 72 h, baja 7 días. `AvisosSoporte`
envía correo al equipo y al solicitante, y una notificación de campana por cada respuesta pública, sin hacer
fallar la petición. `ProcesoComunicacion` cierra los RESUELTO con más de 7 días.

**Administradores de empresa** (`empresas.gestionar`): `GET/POST /empresas/{id}/administradores`,
`PUT …/{idUsuario}` (contraseña vacía = conservar), `PUT …/{idUsuario}/contrasena {nueva}` (204). Cambiar la
contraseña o inactivar revoca sus sesiones.

## Planes y suscripciones

| Petición | Permiso | Respuesta |
|---|---|---|
| `GET /suscripcion/planes` | anónimo | Catálogo de `CatalogoPlanes.Base` con los precios mensuales que fija la plataforma (`plan.*.precio_mensual`; COP con IVA, anual = 10 mensualidades), límites y funciones. |
| `GET /suscripcion`, `GET /suscripcion/pagos` | `suscripcion.leer` | Plan, estado (PRUEBA/ACTIVA/GRATIS), días restantes, límites y uso; historial de pagos. |
| `POST /suscripcion/codigo {codigo, plan, periodo}` | `suscripcion.gestionar` | `{codigo, precio, descuento, total, …}` si el código aplica; 422 con el motivo. El descuento es solo del primer mes. |
| `POST /suscripcion/pagos {plan, periodo, codigoPromocional}` | `suscripcion.gestionar` | 201 `{referencia, url}`: pago PENDIENTE (con el descuento del código) y URL firmada del Web Checkout (integridad = SHA256(ref + centavos + moneda + secreto)). 422 sin llaves o si el código no aplica. Total $0 → pago APROBADO `CODIGO_PROMOCIONAL` aplicado de una vez y `url` vacía (también sin Wompi). |
| `POST /suscripcion/pagos/{referencia}/verificacion {idTransaccion}` | `suscripcion.gestionar` | Consulta la transacción en Wompi y la aplica si está aprobada. |
| `POST /pagos/wompi/eventos` | anónimo | Evento `transaction.updated`; checksum con `Wompi:SecretoEventos` (401 si no coincide). Valor y moneda deben coincidir con el pago. Idempotente. |
| `GET/PUT /empresas/{id}/suscripcion`, `GET /empresas/{id}/suscripcion/pagos` | `empresas.gestionar` | Ajuste manual de la plataforma (plan, estado, vencimiento futuro —su último día debe ser hoy o después—, nota, y solo en ACTIVA `codigoPromocional` opcional —registra el uso y anota el descuento— y `valorPagado` opcional en pesos —crea un pago APROBADO `MAN-…` con método `MANUAL` que cuenta en los ingresos—). |
| `GET/POST /plataforma/codigos-promocionales`, `GET/PUT/DELETE …/{id}`, `GET …/opciones`, `GET …/{id}/motivo-no-eliminar`, `GET …/{id}/usos` | `promociones.gestionar` (SuperAdmin) | Códigos promocionales. Filtros `texto`, `estado`, `vigencia` (PROGRAMADO/VIGENTE/VENCIDO). 409 código repetido o `DELETE` de un código usado o con pagos (se inactiva). |
| `POST /auth/registro {empresa, administrador, aceptaTerminos, comienzo}` | anónimo (límite por IP) | 201 `{sesion, tokens}`: crea empresa, administrador y suscripción según `comienzo`: `GRATIS` (plan Gratis sin vencimiento), `PRUEBA` (por defecto) o `PAGAR` (empieza en Gratis y el frontend abre el pago). Sin `comienzo` se usa el anterior `pagarAhora`. 409 NIT/usuario/correo en uso. |
| `GET /suscripcion/condiciones` | anónimo | `{diasPrueba, planPrueba, nombrePlanPrueba, diasAvisoVencimiento}`: días de prueba que recibe hoy una empresa nueva y desde cuántos días antes del fin se avisa. |
| `POST /suscripcion/prueba` | `suscripcion.gestionar` | Empresa en Gratis que no ha usado la prueba (se registró en Gratis): inicia los días de Profesional que fija hoy la plataforma → `SuscripcionDto`. 422 si ya la usó o tiene un plan. |
| `GET/PUT /plataforma/parametros` | SuperAdmin | Parámetros de la plataforma (`parametros_plataforma`, cada uno con `tipo` DIAS/PESOS y `grupo` MEMBRESIAS/PRECIOS): `suscripcion.dias_prueba` 1–90 (15), `suscripcion.dias_aviso_vencimiento` 1–60 (5), `plan.esencial.precio_mensual`, `plan.profesional.precio_mensual`, `plan.empresarial.precio_mensual` (1.000–100.000.000; por defecto los del catálogo). |
| `GET /plataforma/ingresos?desde=&hasta=` | `empresas.gestionar` (SuperAdmin) | `IngresosPlataformaDto`: pagos APROBADOS con valor por el día (Colombia) en que se aplicaron (Wompi y `MANUAL`), total y pagos vs. el periodo anterior de igual duración, empresas, promedio, descuentos, recurrente mensual de los planes pagados vigentes hoy (anual ÷ 12) y empresas pagando, serie por DIA (≤ 62 días) o MES, por plan/periodo/método, top 10 empresas y detalle (≤ 500). Vacíos = mes actual; 422 si `hasta` < `desde` o más de 3 años. |
| `GET /empresas/resumen-membresias` | `empresas.gestionar` | Conteo por situación (PRUEBA, PRUEBA_POR_VENCER ≤ 3 d, ACTIVA, POR_VENCER ≤ 7 d, GRATIS; no hay VENCIDA). `GET /empresas` filtra por `membresia` y `plan` y devuelve `membresia` (plan, situación, desde/hasta, días, último pago). |

Tablas `suscripciones` (una por empresa; `dias_prueba`, `pendiente_decision` —heredada, ya no se usa—, `plan_vencido`, `fecha_vencimiento`,
`fecha_ultimo_pago`) y `pagos_suscripcion` (`referencia` única). Toda empresa nueva recibe una prueba Profesional de
`suscripcion.dias_prueba` días (15, lo fija la plataforma) y la conserva aunque el parámetro cambie después. El plan o la prueba
duran hasta el final de su último día (Colombia: `DiaFin`, `VencidaEn`, `DiasRestantes`). Desde
`suscripcion.dias_aviso_vencimiento` días antes, `GeneradorNotificaciones.AvisosMembresia` avisa a TODOS los
administradores activos (campana + correo por `ICanalCorreo`, nunca falla la petición): `membresia:{estado}:{día}:por-vencer`
y `…:ultimo-dia`. Al día siguiente, sin pago, `ProcesoComunicacion` (`RevisarVencimientoAsync`, también `GET /suscripcion`)
la deja en GRATIS automáticamente con `plan_vencido`/`fecha_vencimiento`, aplica los límites de Gratis y avisa
`membresia:vencida:{plan}:{día}`. No hay situación VENCIDA ni decisión pendiente (las filas antiguas con
`pendiente_decision` pasan a Gratis); `POST /suscripcion/continuar-gratis` ya no existe. Bajar a un plan
menor inactiva lo que sobre (primero conserva vehículos con asignación vigente y estudiantes en rutas activas, luego los
más antiguos; un vehículo inactivado inactiva sus asignaciones); para activar otro hay que inactivar uno (422).
Funciones del plan: `[RequiereFuncionPlan(f, soloEscritura)]` → 403 "Tu plan X no incluye …" (reportes, monitoreo,
cronograma, escrituras de programación; el mapa del portal exige `GPS_EN_VIVO`). Solo Wompi activa un plan
(evento firmado o consulta del servidor), nunca el navegador. Pagar durante la prueba suma los días que quedan;
renovar el mismo plan extiende; cambiar de plan empieza hoy. Límites: crear o activar vehículos y estudiantes por
encima del plan → 422; lotes GPS sin `GPS_EN_VIVO` → 422; sin `RECORDATORIOS` el proceso no envía cobros. Una
empresa sin fila cuenta como prueba Profesional. La migración `Suscripciones` dio 3 meses de prueba a las
empresas existentes.

**Códigos promocionales** (migración `CodigosPromocionales`): `codigos_promocionales` (global, `codigo` único en
mayúsculas; si llega vacío al crear lo genera el servidor con el `prefijo` opcional — `PREFIJO-XXXXXXXX` o `XXXX-XXXX`,
aleatorio criptográfico sin 0/O/1/I/L — y vacío al editar lo conserva; `tipo_descuento` PORCENTAJE 1–100 o VALOR_FIJO en pesos; `fecha_inicio`/`fecha_fin` de Colombia,
incluidas; `alcance` TODAS/EMPRESAS/PRIMERA_COMPRA; `planes` separados por coma, vacío = todos; `periodo` null =
ambos; `usos_maximos` null = sin límite; `usos_por_empresa`), `codigos_promocionales_empresas` (alcance EMPRESAS) y
`usos_codigo_promocional` (un uso por pago aprobado o activación manual). `pagos_suscripcion` guarda el código y
`descuento_centavos`. Reglas en `ServicioCodigosPromocionales.EvaluarAsync`; el descuento es SOLO del primer mes
(en el anual, una mensualidad; el valor fijo no supera un mes). Los pagos pendientes no cuentan como uso.

## Cronograma de la operación

| Petición | Permiso | Respuesta |
|---|---|---|
| `GET /cronograma?desde=&hasta=` | `rutas.leer` + plan con `CRONOGRAMA` (Profesional, Empresarial) | `CronogramaDto {desde, hasta, dias[]}`: por día `habil` (lunes a viernes), `rutas` (activas con asignación activa vigente ese día hábil, más las que tuvieron recorrido), `finalizados`, `enCurso`, `ausencias` (avisos de los acudientes) y `eventos` (DOCUMENTO, LICENCIA, PAGO —fecha límite de las cuotas de facturas vigentes, con pendientes y valor—, CONTRATO, FIN_ASIGNACION; nivel CRITICA si ya pasó). 422 sin fechas, `hasta` < `desde` o más de 400 días. |
| `GET /cronograma/dia?fecha=` | igual | `DetalleDiaCronogramaDto`: rutas (colegio, placa, conductor, monitora, estudiantes, ausencias y RECOGIDA/ENTREGA con estado PROGRAMADO, EN_CURSO, FINALIZADO o SIN_REGISTRO), avisos de ausencia (estudiante, códigos de ruta, trayecto `""` = ambos, motivo, nota, acudiente, quién confirmó) y eventos. Sin fecha = hoy. |

`ServicioCronograma` (`Application/Operacion/Cronograma.cs`) lee todo por el contexto filtrado (cada empresa ve solo lo
suyo) y aplica las mismas reglas que `calcular-cronograma.ts`. Sin la función responde 403 "Tu plan X no incluye el
cronograma de la operación…".

## Avisos de ausencia, documentos de vehículos, PDF y tema (migración `MembresiasAvisosYDocumentos`)

| Petición | Permiso | Respuesta |
|---|---|---|
| `GET/POST /portal/avisos`, `DELETE /portal/avisos/{id}` | acudiente | Aviso de que un estudiante propio no viaja (`fecha` hoy…+30, `motivo` NO_ASISTE/POR_SU_CUENTA, `trayecto` `""`/RECOGIDA/ENTREGA, `nota` ≤ 300). 409 uno por estudiante y día; 422 trayecto ya finalizado; se retira mientras no esté confirmado ni pasado. |
| `GET /avisos-ausencia?fecha=&rutaId=` | administrador | Avisos del día para Operación › Asignaciones. Las paradas del recorrido traen `aviso`; marcar AUSENTE lo confirma (`confirmado_por`), Deshacer lo revierte. |
| `GET/POST /vehiculos/{id}/documentos`, `GET/PUT/DELETE …/{idDocumento}` | vehículos | Historial (`historial_documentos_vehiculo`): tipo SOAT/TECNOMECANICA/TARJETA_OPERACION/POLIZAS/OTRO, número, entidad, expedición, vencimiento ≥ expedición, archivo PDF/imagen ≤ 2 MB (la lista sin contenido). El último por tipo es `vigente` y fija el vencimiento del vehículo. `vehiculos.foto` como las personas. |
| `GET/PUT /configuracion/documentos` | configuración | Formato de los PDF (`formatos_documentos`, uno por empresa): logo ≤ 400 000 caracteres, nombre comercial, eslogan, contacto, color `#RRGGBB`, pie y notas por documento. |
| `GET/PUT /empresas/actual/tema` | configuración | `OSCURO`/`CLARO` (`empresas.tema`), viaja en `sesion.empresa.tema`. |

**Estado (30 nov 2026):** en el servidor propio (Coolify) Wompi tiene llaves de **sandbox** (producción cuando Wompi
apruebe el comercio), el correo sale por **Brevo** y WhatsApp espera la cuenta de Meta. Sin llaves de Wompi,
`pagosEnLinea` = false, el frontend ofrece "Solicitar por Soporte" y la plataforma activa el plan en Empresas › Plan
(`PUT /empresas/{id}/suscripcion`).

**Configurar Wompi (cuando se active):** llaves del sandbox en las variables `Wompi__*` y, en el panel de Wompi (Desarrolladores ›
URL de eventos), `https://api.rutarola.com/api/v1/pagos/wompi/eventos`.

## Diferencias con el modelo de Lucidchart (`docs/modelo-bd-rutarola.json`)

Se aplicaron para que la BD sirva exactamente lo que usa el frontend:

- `conductores` pasó a `empleados`, con `tipo_empleado` CONDUCTOR/MONITORA, documento, nombres, contrato y
  licencia. El teléfono vive en el empleado; `usuarios` solo guarda credenciales y rol.
- `usuarios.usuario` es el usuario de ingreso, único global; `email` es opcional y único.
- `estudiantes_acudientes` es N:M con `es_principal` (el `acudienteId` del frontend es el principal). Se quitó
  `estudiantes.id_acudiente`. `acudientes.id_usuario` da acceso al portal.
- Tablas nuevas:
  - `colegios_cursos`;
  - `asignaciones_ruta` (vehículo + conductor + monitora con vigencia), por lo que `rutas` ya no tiene vehículo ni conductor;
  - `cotizaciones` (+ `cotizaciones_estudiantes`);
  - `programaciones_cobro`, `plantillas_mensaje` (+ `plantillas_mensaje_archivos`) y `envios_programacion`.
- `viajes_ruta` = recorrido: asignación, trayecto, monitora, snapshot, orden actualizado y `xmin` para
  concurrencia. `paradas_viaje` lleva el snapshot del estudiante, del acudiente y de **su colegio** (`id_colegio`, `nombre_colegio`,
  `direccion_colegio`, migración `RutasVariosColegios`, que también crea `rutas_colegios` copiando `rutas.id_colegio`).
- `facturas` = contrato mensual: acudiente, periodos, valor mensual, snapshot. `facturas_detalle` tiene una
  línea por mes.
- `pagos` = recibos: número, periodo, `id_factura`, snapshot, y uno vigente por factura + mes.
- `gps_vehiculos.direccion` pasó a `rumbo`.
- `sesiones_usuario` guarda `token_hash`, `revocado` y `id_reemplazada_por`.
- `auditoria` tiene `id_empresa` y valores en `jsonb`.
- `notificaciones` tiene `clave`, `categoria`, `nivel`, `leida`, `archivada`, `eliminada` y enlace.
- `vehiculos` tiene `numero_interno`, `tipo` y `linea`. Los vencimientos van en `documentos_vehiculo`, uno por tipo.

## Fases

1. ✅ Base: solución, entidades (36 tablas), configuraciones, migración `Inicial`, docker-compose, seed, health, errores, logs, OpenAPI.
2. ✅ Auth (JWT 15 min + refresh rotativo), permisos por policy, empresas y configuración, aislamiento A/B por HTTP, interceptor en Angular.
3. ✅ Catálogos: colegios (+cursos), vehículos (+documentos), empleados (+credenciales y contrato), vista de
   conductores, acudientes y estudiantes; auditoría; datos demo; el frontend usa estos módulos y el login por HTTP.
4. ✅ Operación: rutas, asignaciones (fecha fin opcional), recorridos de la Ruta del día (inicio/unión, paradas, orden,
   finalizar, eventos) e historial; el frontend usa estos módulos por HTTP.
5. ✅ GPS: lotes de posiciones, última posición, trayecto, mapa de recorridos en curso y hub SignalR
   (`posicion`, `recorridoActualizado`); un recorrido abierto de otro día ya no bloquea el de hoy.
6. ✅ Finanzas: facturas (+detalle mensual), recibos, cotizaciones, programaciones de cobro (+plantillas y adjuntos,
   historial de envíos), reportes (ingresos, pendientes, morosos) y tablero; datos demo por sección; el frontend usa
   estos módulos por HTTP. Después: abonos y recibos de varios meses (`pagos_detalle`), retiros, cotizaciones por
   estudiante con meses y conversión a facturas, y gastos y novedades de vehículos.
7. ✅ Comunicación: notificaciones generadas por el servidor (bandeja por usuario), proceso periódico de
   recordatorios de cobro con registro de WhatsApp (correo por Brevo; WhatsApp por la API de Meta) y portal del
   acudiente; datos demo con fechas históricas; el frontend usa notificaciones y portal por HTTP.
8. ✅ Integración final: GPS desde la Ruta del día y mapas (administrador, historial, acudiente) sobre el hub,
   avisos por grupos de empleado/acudiente, retención GPS, parámetros de la empresa aplicados, cambio de
   contraseña, plataforma de empresas en el frontend, URL de conexión del proveedor y blueprint de Render.
9. ✅ Soporte y planes: tickets con flujo de QA/pruebas/validación, reuniones y correo (Brevo/SMTP); administradores
   de cada empresa desde la plataforma; planes con prueba de 3 meses, límites, pago con Wompi y registro público.
