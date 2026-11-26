# Ticketera

Aplicación Blazor Server en español, .NET 10, ASP.NET Core Identity, EF Core y PostgreSQL. Incluye interfaz adaptable a móviles, empresas con foto/logo, proyectos y líderes, tickets con consultor y auditor, presupuesto de horas, prioridades y fecha objetivo.

## Acceso local

```powershell
dotnet restore
dotnet run --launch-profile https
```

Abrir https://localhost:7212. La cuenta inicial utiliza el correo y la contraseña configurados en `Bootstrap:AdminEmail` y `Bootstrap:AdminPassword`. Se solicita una contraseña nueva en el primer ingreso. No hay registro público.

Configura la conexión y los datos del administrador en el almacén local de `dotnet user-secrets`, fuera del repositorio, antes de ejecutar por primera vez. El perfil HTTPS fija ambos indicadores de entorno en Development. El almacén pertenece al usuario de Windows que ejecuta la terminal: si aparece el error de conexión ausente, configurar los secretos desde esa misma sesión siguiendo la sección de configuración. Copiar el proyecto no copia los secretos.

Cada instalación utiliza su propia base PostgreSQL. En desarrollo local puede usarse `SSL Mode=Disable` si el servidor no dispone de TLS. **La aplicación exige `SSL Mode=VerifyFull` en producción.**

Para confiar en el certificado HTTPS de desarrollo, ejecutar `dotnet dev-certs https --trust` y aceptar personalmente la confirmación de Windows. Una vista previa exclusivamente local puede iniciarse con `dotnet run -- --Preview:Http=true --urls http://localhost:5118`. Esta opción solo tiene efecto en Development; no debe exponerse a una red pública.

## Configuración e inicialización

En otro equipo, configurar secretos propios, sin incorporarlos a archivos versionados:

```powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=SERVIDOR;Port=5432;Database=ticketera;Username=USUARIO;Password=CONTRASEÑA;SSL Mode=VerifyFull"
dotnet user-secrets set "Bootstrap:AdminEmail" "admin@example.com"
dotnet user-secrets set "Bootstrap:AdminPassword" "CONTRASEÑA_TEMPORAL"
dotnet tool restore
dotnet run -- --initialize
```

`--initialize` aplica las migraciones y crea los cuatro perfiles y el administrador si falta. Es idempotente: no restablece contraseñas ni reactiva cuentas existentes. El correo del administrador es obligatorio y debe ser válido; no existe una cuenta corporativa predeterminada. No se insertan empresas o tickets ficticios en la base principal.

`Database:AutoMigrate` está desactivado por defecto. En producción aplicar las migraciones durante el despliegue con una cuenta que pueda modificar el esquema y utilizar una cuenta de ejecución con permisos limitados sobre las tablas y secuencias necesarias.

## Publicar en GitHub

Los archivos `appsettings.json` y `appsettings.Development.json` contienen únicamente opciones públicas. Mantenerlos libres de conexiones, usuarios, contraseñas y tokens. La aplicación carga `user-secrets` en Development y variables de entorno en cualquier entorno; los archivos `.env` y `appsettings.Local.json` no se cargan automáticamente.

Para producción, inyectar `ConnectionStrings__DefaultConnection` desde el gestor de secretos del alojamiento. Para inicializar una base nueva, inyectar también `Bootstrap__AdminEmail` y `Bootstrap__AdminPassword`. No guardar esos valores en el Dockerfile, perfiles de publicación o archivos versionados.

`.gitignore` excluye configuraciones privadas `appsettings.*.json` (salvo Development y Example), `.env*`, secretos, bases locales, volcados, certificados privados, publicaciones, artefactos y carpetas de compilación. `.dockerignore` evita incluirlos en el contexto de construcción y el proyecto excluye las configuraciones privadas de la salida de compilación y publicación. Los modelos y las migraciones de EF Core sí se versionan: describen el esquema y no contienen la conexión de una instalación.

Antes del primer commit, revisar `git status --short` y `git diff --cached`; no usar `git add -f` para los archivos excluidos. Git no aplica las exclusiones a archivos ya versionados: si se reutiliza un repositorio que contenía secretos, retirarlos del índice y del historial, y rotar las credenciales expuestas. Los valores de ejemplo de este README son marcadores de posición y deben reemplazarse por los propios en el almacén de secretos.

## Permisos

| Perfil | Acceso |
| --- | --- |
| Administrador | Todas las empresas, proyectos y tickets; crear/editar empresas y proyectos; crear tickets y reasignarlos; crear/eliminar acceso de usuarios y restablecer contraseñas; aprobar/devolver cierres y reabrir tickets; auditoría. |
| Líder | Ver los proyectos que se le asignan y todos sus tickets; crear tickets en esos proyectos, asignando consultor y auditor activos. |
| Consultor | Ver únicamente sus tickets asignados y su contexto de empresa/proyecto; registrar avances y horas; solicitar cierre. |
| Auditor | Ver únicamente sus tickets asignados y su contexto de empresa/proyecto; registrar avances y horas; solicitar cierre. |

Cada usuario tiene un perfil. Un líder puede dirigir varios proyectos. Cada ticket requiere dos personas diferentes para la ejecución y la auditoría. Las solicitudes de cierre suspenden los avances hasta que el administrador aprueba o devuelve la solicitud. Las horas se registran con avances; una solicitud o decisión de cierre no agrega horas. Es posible superar el presupuesto, con un aviso visible.

La eliminación de usuarios desactiva el acceso, revoca su sesión y conserva los autores del historial. El administrador puede reactivar la cuenta o reasignar sus tickets. No puede eliminar su propio acceso ni dejar el sistema sin administradores activos.

## Seguridad y datos

- Contraseñas con hash de Identity, complejidad mínima y bloqueo de 15 minutos tras cinco intentos fallidos; límite adicional de intentos de acceso por IP.
- Cambio obligatorio de contraseñas temporales; restablecimiento restringido al administrador.
- Cookies HttpOnly y Secure, protección antifalsificación en formularios y cierre de sesión, encabezados de seguridad y control de acceso en cada operación del servidor.
- Se comprueban cuenta activa, sello de seguridad y perfil vigente desde la base; las sesiones interactivas se revalidan cada minuto.
- EF Core parametriza las consultas. Contextos independientes por operación, claves foráneas restrictivas, índices para asignaciones/estados/proyectos, horas `numeric(10,2)`, restricciones de integridad y concurrencia optimista con `xmin`.
- Avances, cambios administrativos y decisiones de cierre dejan autor y fecha UTC; la interfaz presenta la hora de Santiago.
- Fotos PNG/JPEG/WebP hasta 2 MB y 16 megapíxeles: se decodifican y regeneran como miniaturas PNG de hasta 320 px, sin conservar metadatos ni aceptar SVG. Los logos solo se sirven a usuarios con acceso a su empresa y sin caché compartida.
- Los mensajes de error de la interfaz no muestran detalles internos ni credenciales. Los registros operativos requieren acceso restringido en el servidor.

## Despliegue formal

Publicar con `dotnet publish -c Release` o construir el Dockerfile. El contenedor utiliza un usuario sin privilegios y bibliotecas nativas de SkiaSharp para Linux; el contenedor no se ha probado en este equipo.

Configurar `ASPNETCORE_ENVIRONMENT=Production`, `AllowedHosts=tu.dominio.cl`, `ConnectionStrings__DefaultConnection` con `SSL Mode=VerifyFull`, y TLS en PostgreSQL con un certificado cuya cadena y nombre sean válidos. Si se usa una CA privada, agregar `Root Certificate=/ruta/ca.crt` a la conexión. La opción de vista previa HTTP queda ignorada en Production.

La publicación requiere HTTPS directo en Kestrel o un proxy HTTPS confiable. Con proxy, configurar `ReverseProxy__KnownProxy` con su IP y habilitar WebSockets. El servidor debe mantener las claves de Data Protection en almacenamiento persistente y privado; puede indicarse `Security__DataProtectionPath`. En varias réplicas compartir las claves y configurar afinidad de sesiones para Blazor Server. No habilitar migraciones automáticas en todas las réplicas.

Programar copias de seguridad PostgreSQL y probar su restauración. Restringir el puerto de PostgreSQL a los servidores de aplicación, proteger las claves y secretos del host y rotar las credenciales iniciales antes de operar. La auditoría interna conserva acciones del portal; no reemplaza registros de infraestructura ni una auditoría independiente de seguridad. MFA y envío de correos no están implementados.

## Identidad visual

La interfaz utiliza el nombre Ticketera y un icono genérico de ticket en el acceso, el menú, la barra móvil y el favicon. La paleta usa violeta y grises neutros. Recursos y personalización en [docs/BRANDING.md](docs/BRANDING.md).

## Verificación

```powershell
dotnet build
$env:TICKETERA_TEST_CONNECTION = "CONEXIÓN_POSTGRESQL_DE_PRUEBAS"
dotnet test tests/Ticketera.Tests
dotnet list package --vulnerable --include-transitive
```

Las pruebas crean un esquema aleatorio `test_<guid>` en la base indicada y lo eliminan al terminar. No modifican las tablas de la aplicación; necesitan permiso para crear y eliminar su esquema temporal. Si se interrumpe el proceso, revisar y eliminar únicamente ese esquema de prueba después de comprobar que no está en uso.

Se verifican permisos entre clientes, creación por líderes, ciclo de avances/cierre/reapertura, versiones antiguas, horas y perfiles inválidos, creación y desactivación de cuentas, hashes, cambios de contraseña temporales, fotos, consultas por perfil e inicialización idempotente.

La prueba HTTP de primer ingreso verifica que una cuenta con contraseña temporal pueda cargar las hojas de estilo y el logo con su sesión activa, mientras las páginas protegidas siguen redirigiendo al cambio obligatorio de contraseña.

`tests/PreviewSeeder` prepara datos de demostración en otro esquema temporal `preview_<guid>`, registra su conexión en `artifacts/preview.json` (ignorado) y los elimina con `dotnet run --project tests/PreviewSeeder -- cleanup`. Nunca usar esos datos en el espacio principal. Borrar el archivo temporal tras la limpieza; contiene una conexión privada.

Referencias: [Identity y seguridad Blazor](https://learn.microsoft.com/aspnet/core/blazor/security/?view=aspnetcore-10.0), [EF Core en Blazor](https://learn.microsoft.com/aspnet/core/blazor/blazor-ef-core?view=aspnetcore-10.0), [TLS en Npgsql](https://www.npgsql.org/doc/security.html).


