Alfred Desktop 1.0 — instalación Windows x64
==========================================

Ejecuta Alfred-Desktop-v<version>-win-x64-setup.exe. Instala para tu usuario en:
%LOCALAPPDATA%\Programs\Alfred Desktop
Lo registra en Aplicaciones instaladas y en Inicio. Puedes crear un acceso
directo en el escritorio. Incluye .NET 11, Windows App SDK, runtime Visual C++
y PDFium; no necesitas instalar Visual Studio o .NET para ejecutarlo.
Windows 10 2004 (19041) o posterior, x64.

Conexión al servidor
-------------------
Desktop necesita un Alfred Server separado, local o remoto. En Configuración,
Conexión, crea el perfil con URL base, clave y modelo del servidor autorizado.
Para el servidor local la URL habitual es http://127.0.0.1:8080.
Configura e inicia Server antes de conversar. Este setup no instala ni arranca
Server y no importa ni sobrescribe el perfil de la aplicación Alfred original.
Cerrar Desktop no detiene el Server compartido.

En la sección Servidor puedes ver el modelo residente cargado por cualquier
cliente, los recursos y la política global de inactividad. Cargar/liberar exige
models:manage; ver estado requiere system:read y models:read; guardar inactividad
requiere system:manage. El modelo elegido para el chat se conserva. La vista
se actualiza cada 10 segundos y también con Actualizar. No cambia ajustes al abrir.

Tus conexiones, claves protegidas por DPAPI, historial y preferencias quedan en
%APPDATA%\AlfredDesktop, separados del directorio de instalación.
Para migrar datos legacy utiliza la guía docs/MIGRATION.md del repositorio.
El instalador no incluye modelos, claves, conversaciones ni datos de prueba.

Actualizar o desinstalar
-----------------------
Cierra Desktop antes de actualizar o desinstalar. Ejecutar de nuevo el setup
actualiza esta misma aplicación, sin sustituir Alfred original. Desinstalar
desde Windows conserva tu perfil y no elimina modelos ni datos de Server.
El setup no fuerza el cierre de aplicaciones ni modifica el PATH global.

Generar el setup desde el repositorio
-----------------------------------
.\installer.ps1 -NoRestore
Opciones: -SkipBuild para un Release ya validado; -InnoCompiler C:\ruta\ISCC.exe;
-VisualStudioRoot para otra ubicación VS. Inno Setup 6/7 debe estar disponible;
no se descarga automáticamente. El build completo conserva su fetch PDFium
fijado; con caché local no necesita descargarlo.
Salida: out\installers\<ejecución>\Alfred-Desktop-v<version>-win-x64-setup.exe
Incluye package-manifest.json (hashes del payload) y setup.exe.sha256.
Los binarios generados no están firmados con certificado de publicación.
