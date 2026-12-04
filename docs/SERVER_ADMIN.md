# Administración del Server desde Desktop

La sección **Servidor** consulta el estado global del motor compartido, independiente del modelo seleccionado para el chat de Desktop. Muestra el modelo residente aunque lo haya cargado CLI u otro cliente. Cargar o liberar desde esta sección conserva la selección del chat; una consulta posterior de cualquier cliente puede cargar su modelo de nuevo.

Se usa la URL y clave del perfil activo. Lectura: `system:read` y `models:read`. Carga/liberación: `models:manage` y permiso sobre el modelo. Política global de inactividad: `system:manage`. Una clave solo de inferencia no obtiene acceso administrativo por abrir la sección. Server valida cada operación.

## Controles

- **Actualizar** consulta estado, catálogo, recursos y política; también se actualizan cada 10 segundos mientras la sección está abierta. Salir de ella cancela la monitorización.
- **Liberar modelo cargado** actúa sobre el ID administrativo del modelo residente observado en Server, no sobre el modelo seleccionado para el chat. Los controles de cada fila permiten **Cargar en Server** o **Liberar memoria** por modelo.
- **Recursos** muestra VRAM usada/total del dispositivo y RAM disponible/total del sistema. No atribuye toda la memoria del equipo al modelo ni sustituye lecturas ausentes por ceros.
- **Liberación automática por inactividad**: 0 mantiene el modelo residente; 1–86400 son segundos sin consultas. Editar prepara un borrador; **Aplicar política en Server** lo guarda para todos los clientes. Abrir/actualizar la sección no modifica esta política y la monitorización conserva un borrador que esté editándose.

Durante carga o generación, el contrato actual devuelve `state=processing` y no publica el ID del modelo. La vista muestra esa limitación y deshabilita acciones de memoria mientras está ocupado; no presenta el modelo del chat como si fuera el residente. Al finalizar se consulta el ID real. Server no necesita una actualización para esta sección.

La liberación usa la API y conserva GGUF, claves y conversaciones. No detiene el proceso Server ni impide nuevas cargas por demanda. Cerrar Desktop deja vivo al Server compartido. La sección no altera servicios, firewall, puertos o arranque del sistema.

## Validación

`tests/server_admin_contract.py` inicia Server CPU aislado, registra ambos GGUF en sitio y usa claves distintas para Desktop, cliente externo, lector e inferencia. Un cliente externo carga Qwen mientras Desktop selecciona Inkling; se verifican observación y liberación correctas, carga independiente del chat, destino obsoleto que no libera otro modelo, generación real ocupada sin estado inventado, denegación de operaciones sin permisos, política sin cambios por lecturas, persistencia tras reinicio y cierre de cliente sin cerrar Server. También comprueba que no se copian ni cambian tamaño/mtime de los pesos.

Resultado: **12/12** (`installer-evidence/desktop-1.0.4-server-admin.json`); contrato local **7/7** (`installer-evidence/desktop-1.0.4-client-unit.json`). El Server instalado y la GPU de producción no se usaron para estas pruebas. Build WinUI exit 0; no se automatizó visualmente la página en esta versión.
