# Administración del Server desde Desktop

La sección **Servidor** consulta el estado global del motor compartido, independiente del modelo seleccionado para el chat de Desktop. Muestra el modelo residente aunque lo haya cargado CLI u otro cliente. Cargar o liberar desde esta sección conserva la selección del chat; una consulta posterior de cualquier cliente puede cargar su modelo de nuevo.

Se usa la URL y clave del perfil activo. Lectura: `system:read` y `models:read`. Carga/liberación: `models:manage` y permiso sobre el modelo. Política global de inactividad: `system:manage`. Una clave solo de inferencia no obtiene acceso administrativo por abrir la sección. Server valida cada operación.

## Controles

- **Actualizar** consulta estado, catálogo, recursos y política; también se actualizan cada 10 segundos mientras la sección está abierta. Salir de ella cancela la monitorización.
- **Liberar modelo cargado** actúa sobre el ID administrativo del modelo residente observado en Server, no sobre el modelo seleccionado para el chat. Los controles de cada fila permiten **Cargar en Server** o **Liberar memoria** por modelo.
- **Recursos** muestra VRAM usada/total del dispositivo y RAM disponible/total del sistema. No atribuye toda la memoria del equipo al modelo ni sustituye lecturas ausentes por ceros.
- **Liberación automática por inactividad**: 0 mantiene el modelo residente; 1–86400 son segundos sin consultas. Editar prepara un borrador; **Aplicar política en Server** lo guarda para todos los clientes. Abrir/actualizar la sección no modifica esta política y la monitorización conserva un borrador que esté editándose.

Durante carga o generación, el contrato devuelve `state=processing` o `loading` y no publica el ID del modelo. La vista muestra esa limitación y deshabilita acciones de memoria mientras está ocupado; no presenta el modelo del chat como si fuera el residente. Al finalizar se consulta el ID real. Los controles originales de carga/liberación mantienen compatibilidad; la medición aislada descrita abajo requiere Server 1.0.15.

La liberación usa la API y conserva GGUF, claves y conversaciones. No detiene el proceso Server ni impide nuevas cargas por demanda. Cerrar Desktop deja vivo al Server compartido. La sección no altera servicios, firewall, puertos o arranque del sistema.

## Validación

`tests/server_admin_contract.py` inicia Server CPU aislado, registra ambos GGUF en sitio y usa claves distintas para Desktop, cliente externo, lector e inferencia. Un cliente externo carga Qwen mientras Desktop selecciona Inkling; se verifican observación y liberación correctas, carga independiente del chat, destino obsoleto que no libera otro modelo, generación real ocupada sin estado inventado, denegación de operaciones sin permisos, política sin cambios por lecturas, persistencia tras reinicio y cierre de cliente sin cerrar Server. También comprueba que no se copian ni cambian tamaño/mtime de los pesos.

Resultado: **12/12** (`installer-evidence/desktop-1.0.4-server-admin.json`); contrato local **7/7** (`installer-evidence/desktop-1.0.4-client-unit.json`). El Server instalado y la GPU de producción no se usaron para estas pruebas. Build WinUI exit 0; no se automatizó visualmente la página en esta versión.


## Calibración aislada · Desktop 1.0.10 / Server 1.0.15

La lectura reconoce API de calibración 1–3. Medir requiere API 3, permisos
existentes y scheduler conocido, sin solicitudes activas/en cola. Se verifica
la capacidad de nuevo al iniciar; el cuerpo incluye `resources: {}` para que
un Server API 1 sustituido después de la consulta rechace la petición. No hay
fallback a calibración antigua ni escritura de preferencias para evaluar.

`calibrating` se presenta como ocupado, sin atribuir el plan experimental al
modelo de producción. Se deshabilitan carga/liberación, cambios de política y
acciones de descarga durante mantenimiento. Consultar y cancelar son operaciones
separadas; la cancelación conserva la validación de permisos del Server.

El contador descuenta el calentamiento y separa cinco medidas de held-out. Los
registros muestran tarea, presupuesto, ocupación, recursos medidos y fallback;
contexto asignado no significa calidad validada en toda la ventana. La asignación
muestra ambos hilos, FA desconocida si no es observable y costes de checkpoint
cuando existen. Null no se convierte en coste cero.

El botón mide chat corto con 96 tokens; selección de tareas/presupuestos, flags automáticos de
seis recursos y búsqueda de candidatos siguen pendientes. La UI no replica el
planificador ni activa automáticamente recomendaciones.

Contrato dirigido, después de compilar `tests/ClientContract` en Release:

```powershell
python tests/calibration_server_contract.py --server ../alfred-server/out/consolidation115-final-cpu/alfred-server.exe --model <GGUF-local-Llama> --client out/client110-contract/ClientContract.dll --server-tests ../alfred-server/tests --output out/new-calibration-client.json
```

El wrapper crea Server CPU, claves y perfil temporales; comprueba permisos de
lector, estado ocupado sin plan experimental, cancelación, resultado verificado
y preferencias/revisión intactas. No abre el perfil habitual ni ejecuta la app
instalada. La validación visual previa no se presenta como captura de 1.0.10.
