# Correcciones de Desktop

## 1.0.10 — calibración aislada y alcance de diagnóstico · 15 diciembre 2026

Se corrige la detección limitada a API 1, que ocultaba API 2/3. Lectura compatible;
medir exige API 3, roles y scheduler libre, revalida la capacidad y envía candidato
privado. Reconoce calibrating sin mostrar plan experimental; mantiene cancelación
separada. El job short_chat96 no activa flags ni cambia selección/presupuestos.
El contador distingue warmup, cinco medidas y held-out. Se muestra ocupación y
respaldo, ambos hilos, FA desconocida y coste real de checkpoints; una asignación
no se etiqueta como calidad de toda la ventana.

WinUI Release sin errores ni advertencias,7/7 contrato local y3/3 contra Server CPU
1.0.15 temporal: permisos de lector, mantenimiento/cancelación, preferencias y
revisión intactas. No se usó el perfil habitual ni se ejecutaron herramientas.
No hay automatización visual nueva. Controles completos de recursos automáticos,
tareas y presupuestos siguen pendientes. [Contrato y reproducción](SERVER_ADMIN.md).

Instalador 1.0.10 no instalado;599 archivos verificados por tamaño/SHA, componentes
x64, licencias y runtime autocontenido, sin Server/GGUF/perfil. Revisión embebida
14e8930. [Identidades, hashes y evidencia](installer-evidence/desktop-1.0.10-delivery.json).

## 1.0.4 — sección Servidor

Nueva vista de administración global: detecta el modelo residente cargado desde CLI u otro cliente, permite cargar/liberar por ID administrativo, muestra recursos del sistema y administra la descarga automática por inactividad. Conserva el modelo seleccionado en el chat. Son controles separados de las preferencias de generación del cliente; al abrir o refrescar no escribe políticas.

Compatible con la API de Server 1.0 existente; actualizar solo Desktop. Requiere permisos administrativos explícitos. Si Server está ocupado, la vista muestra que el ID no está disponible en el contrato actual y deshabilita acciones de memoria, en vez de atribuirle el modelo seleccionado de Desktop.

Build WinUI/contrato exit 0; **12/12** pruebas contra Server CPU real, claves independientes y GGUF existentes; **7/7** contrato local. Incluye una inferencia real desde otro cliente y liberación del objetivo correcto, permisos negativos, persistencia y aislamiento del chat. [Guía y alcance de pruebas](SERVER_ADMIN.md). No se ejecutó automatización visual de esta página.

## 1.0.3 — nombres visibles de modelos

En Modelos, **Renombrar** permite guardar un nombre de hasta 80 caracteres. Vaciarlo restaura el nombre del GGUF. El catálogo, el selector superior, sus recientes y el selector de preferencias muestran la misma etiqueta; por defecto se usa el nombre del archivo cuando Server lo proporciona. El ID permanece visible debajo del nombre en la lista.

Las etiquetas son preferencias locales protegidas por DPAPI, vinculadas a URL normalizada del Server e ID del modelo. Persisten al cerrar Desktop y no alteran selección, registro, permisos o GGUF; tampoco se envían al modelo como instrucciones. Actualizar solo Desktop con el setup 1.0.3. Server conserva su instalación.

Validación: build WinUI/contrato exit 0, contrato local **7/7** (`installer-evidence/desktop-1.0.3-client-unit.json`), servicios de producción contra Server CPU real y ambos GGUF **9/9** (`installer-evidence/desktop-1.0.3-model-names.json`). Se comprueban persistencia, aislamiento entre servidores/modelos, rechazo de nombres inválidos, restauración, etiquetas de catálogo y registro Server idéntico antes/después; hashes originales de ambos GGUF y cero copias. No se ejecutó automatización visual del diálogo en esta versión.

## 1.0.2 — importación de GGUF

«Importar GGUF» y «Registrar ruta del servidor» enviaban solo `path`, aunque Server exige `id` y `path`. Producía HTTP 400: `An explicit model id and approved server path are required`. Ambos flujos usan ahora `AlfredApiClient.ImportServerModelAsync`, que envía un ID local estable basado en la ruta completa y conserva la ruta del servidor sin resolverla con el sistema de archivos del cliente.

Server conserva sus comprobaciones de permisos, raíces autorizadas, formato y SHA-256. No se cambió su API ni se copiaron pesos. La prueba `tests/model_import_contract.py` usa los servicios de producción de Desktop y un Server CPU real aislado: reproduce el request antiguo rechazado, importa los dos GGUF originales, verifica catálogo y resolución de IDs, reintenta desde el segundo flujo sin duplicados, comprueba hashes/tamaño/mtime y rechaza una raíz no autorizada. Resultado: **7/7** en `installer-evidence/desktop-1.0.2-model-import.json`; además **5/5** del contrato local. Esto valida los servicios de ambos flujos, no una interacción visual con los botones.

Reproducción (rutas explícitas a un Server y al contrato compilado):

```powershell
dotnet build tests/ClientContract/ClientContract.csproj -c Release
python tests/model_import_contract.py --server <alfred-server.exe> --contract <ClientContract.dll> --models-dir <carpeta-de-los-dos-GGUF> --output out/model-import-result.json
```

Instalar el setup 1.0.2 sobre Desktop anterior y repetir la importación. Mover un GGUF a `AlfredServer/models` no lo registra automáticamente. La clave necesita `models:manage`; el archivo debe estar en una raíz aprobada del Server. Los archivos se registran en sitio. El parche conserva las correcciones 1.0.1.

## 1.0.1 — errores al consultar modelos

El selector superior y la página Modelos tenían esperas asíncronas sin capturar fallos de conexión/autorización. Se reprodujo en la versión instalada un cierre nativo `0xc000027b` después de un HTTP 401 al abrir el selector, con perfil aislado. Se añadieron límites de manejo de errores, mensajes de conexión y acceso a Configuración; se suprimen cambios de configuración durante `InitializeComponent` y la apertura duplicada del flyout.

Build y contrato local 5/5 pasaron. La comprobación visual de la versión corregida se interrumpió por Esc y permanece pendiente: no se presenta como PASS. `tests/model_navigation_session.py` prepara fixtures HTTP locales para repetir 401, desconexión y catálogo disponible sin utilizar perfiles ni claves reales. El problema de identificación de copias de la aplicación por la herramienta visual y un intento de renombrar el apphost se registraron solo en artefactos locales ignorados; no se atribuyen a Server.
