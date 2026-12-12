# Alfred Desktop 1.0.6

## Novedades de 1.0.6

- En **Servidor → Acceso a red privada** puedes consultar el estado de HTTPS y los cambios pendientes de reinicio con `system:read`. Esta función requiere Alfred Server 1.0.5 compilado con soporte TLS nativo.
- Con conexión directa a loopback y permiso `system:manage`, puedes guardar la IPv4 del servidor, el puerto y los clientes permitidos. Prepara primero un certificado válido para esa IP. Los cambios se aplican al reiniciar Server.
- El panel muestra la identidad del ejecutable, la asignación efectiva de recursos y los contadores MTP cuando el servidor los proporciona. Puedes actualizar manualmente o cada 5, 10 o 30 segundos.

## Catálogo y calibración

- El catálogo muestra nombres legibles, alias y el tamaño conjunto de los fragmentos GGUF. Elige la unidad según el tamaño del archivo.
- El panel de servidor muestra la revisión del motor, los recursos, la actividad y la cola. Con los permisos correspondientes permite consultar, iniciar y cancelar calibraciones.
- Para usar estas funciones con Alfred Server 1.0.5, comprueba que la clave dispone de `system:read` y `models:read`. Ejecutar calibraciones requiere además `calibration:manage`, `models:manage` e `inference:execute`. Actualizar Desktop mantiene independiente la instalación del servidor.

## Compilación

Cliente WinUI independiente, .NET 11. Fuentes administradas y assets en `ui/Alfred.UI`; sin motor nativo ni fuentes de Server. Compilar con Visual Studio 2026 y el SDK 11.0.100 o compatible según global.json:

```powershell
./scripts/build-desktop.ps1 -VisualStudioRoot 'C:/Program Files/Microsoft Visual Studio/18/Community'
```

Los paquetes NuGet están fijados en el proyecto. No se requiere un checkout de Server para compilar. El ejecutable resultante es `ui/Alfred.UI/bin/x64/Release/net11.0-windows10.0.19041.0/win-x64/Alfred.Desktop.exe`. La carpeta `H:` de referencia no es obligatoria. No incorpora servicio ni motor embebido.

Para generar el setup independiente Windows x64: `./installer.ps1 -NoRestore` (omitir `-NoRestore` si todavía faltan paquetes restaurados). Compila Release autocontenido y genera `out/installers/<ejecución>/Alfred-Desktop-v<versión>-win-x64-setup.exe` (actualmente 1.0.6). Requiere Inno Setup 6/7 o `-InnoCompiler <ISCC.exe>`; `-SkipBuild` empaqueta un Release existente. Incluye .NET, Windows App SDK, PDFium y Visual C++ app-local. Instala por usuario, con entrada propia de Windows y desinstalador. [Instalación y conexión](docs/INSTALLATION.md), [correcciones](docs/RELEASE_NOTES.md).

La sección [Servidor](docs/SERVER_ADMIN.md) permite observar el modelo global cargado por cualquier cliente, cargar/liberar modelos y administrar la política de inactividad, sin cambiar la selección del chat. Usa exclusivamente la API existente y los permisos de la clave activa.

En Configuración → Conexión crea un perfil con URL, clave propia y modelo del catálogo. [Guía de conexión](docs/CONNECTION.md), [migración y rollback](docs/MIGRATION.md), [contrato](docs/contracts/openapi-v1.json). El historial, memoria, personalidad, documentos y preferencias pertenecen al cliente; Server recibe mensajes explícitos. Cerrar Desktop no detiene el servidor compartido.

El build manual descarga PDFium fijado y verifica SHA-256; conserva sus licencias. Con el cache `out/pdfium` funciona sin red. `-WithoutPdf` permite compilar sin extracción PDF; esa función requiere la DLL nativa. Las pruebas del cliente se ejecutan con `dotnet run --project tests/ClientContract/ClientContract.csproj -c Release -- unit` y `python tests/test_migration.py`.

Licencia Apache 2.0 original en LICENSE.txt. Windows App SDK y Windows SDK BuildTools conservan sus licencias de paquetes. Los assets existentes y su historial se conservan. Extraído del commit original `df8137a3ac9d85e9c1ed4e543896b829eef14c82` con historia filtrada de UI.
