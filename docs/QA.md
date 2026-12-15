# QA de Alfred Desktop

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

## Histórico · migración del 3 de diciembre de 2026

Se compiló Desktop .NET 11 x64 independiente, sin fuentes del motor/Server. El contrato ejecutable enlaza los servicios de producción, no un transporte de prueba. Los resultados locales están en `evidence/phase11-client-unit-complete.json` (5/5): DPAPI y credenciales vinculadas a conexión, importación AES-GCM e idempotencia, historial/revisiones/búsqueda/edición/borrado, extracción PDFium sin Server y rollback atómico ante cifrado corrupto. `phase11-migration-tests.txt` valida snapshot SQLite solo lectura, BOM, DPAPI, backup, idempotencia y cero copias de modelos.

La copia real aislada conservó 60 conversaciones, 122 mensajes y 7 ajustes. SHA-256 original sin cambios y cero modelos copiados; `phase11-real-profile-verification.json` y `phase11-real-profile-inspect.json`. La copia no se activó como perfil de producción. El original y la clave correspondiente permanecen como rollback.

QA visual realizada sobre un perfil temporal con una clave de prueba y conversaciones sintéticas: ventana «Alfred Desktop», chat, selector de modelo, catálogo, configuración de conexión (PasswordBox vacío), metadatos administrativos de claves y listado de historial. Se envió «Responde brevemente en español: hola.» y se recibió «Hola. ¿En qué puedo ayudarte?» por SSE. La captura mostró conteo de contexto 119/4096 y respuesta en 3,3 s. No se crearon/revocaron claves mediante automatización visual; esa operación se valida por contrato HTTP.

Hallazgos corregidos: identidad del ejecutable separada de la app antigua, bienvenida válida para conexión remota, fechas legibles, tamaños redondeados, métricas basadas en tokens reales (sin fallback por caracteres), contador disponible para claves de inferencia, defaults públicos sin requerir administración y recursos actuales separados de preferencias. Las recomendaciones automáticas preparan un borrador aproximado y la lectura de política de inactividad no escribe cambios. Estos cambios se recompilaron; las capturas previas no se presentan como capturas de una versión posterior.

Se cerró únicamente la ventana de prueba. El helper verificó que el Server compartido seguía saludable antes de terminar su proceso aislado; `phase11-ui-qa.json`. Ninguna prueba usa conversaciones privadas para prompting o screenshots. `tests/ui_session.py` en Server permite repetir la sesión con rutas explícitas a ejecutables y contrato del cliente.

No hubo segundo host/TLS remoto. La guía de Server incluye prueba reproducible y limitación explícita. No se añadió instalador ni se activó OpenRouter. Los contratos y evidencia cruzada están en Server; en Desktop la fuente del contrato público se conserva como snapshot `contracts/openapi-v1.json`.

Una segunda sesión visual (`phase11-ui-release.json`) confirmó la bienvenida del servidor seleccionado, conteo «no disponible» con modelo descargado, timeout 0 y borrador de recursos marcado «Sugerencia aproximada». Después de abrir modelos y solicitar esa sugerencia se comprobó la DB aislada en modo lectura: una entrada de modelo, recursos sin cambios y ninguna política idle persistida (`phase11-ui-readonly.json`). La ventana se cerró y el Server seguía vivo. Las últimas etiquetas de accesibilidad/razonamiento y límites de UI se recompilaron después de esa captura.
