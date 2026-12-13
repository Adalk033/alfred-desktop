# API Keys en Desktop 1.0.8

En Configuración eliges el servidor y guardas la clave con la que se conecta Desktop. En **API Keys** administras las credenciales del servidor activo. Comprueba la dirección que aparece en el encabezado antes de cambiar permisos. Desktop guarda secretos de conexión mediante protección del sistema operativo. Las claves emitidas para otras aplicaciones solo se muestran al crear o rotar.

## Crear y conectar

1. Selecciona **Nueva clave**. Indica nombre, aplicación, descripción y etiquetas. Usa un nombre diferente para cada integración.
2. Selecciona el perfil mínimo y revisa las casillas individuales. Para un cliente que enumera modelos y genera respuestas usa **Inferencia y catálogo**. Para monitorización usa lectura de sistema y consumo. El perfil de administrador permite emitir otras claves cuando tiene acceso a todos los modelos y no caduca.
3. Sustituye el asterisco por identificadores local/… separados por comas si quieres limitar los modelos. Marca **Sin acceso a modelos** para dejar vacía la ACL. Configura solicitudes por minuto, concurrencia, tokens por minuto, día y mes, presupuesto de generación y vigencia. Los tokens por solicitud incluyen la entrada y el máximo de salida reservado. Cero tokens diarios elimina el límite. La fecha personalizada vence al principio de ese día local.
4. Revisa el resumen y confirma. Usa **Comprobar conexión** para consultar la identidad en /api/v1/session. Esta prueba no ejecuta inferencia ni comprueba la cuota. Guarda el secreto inmediatamente. El botón Copiar excluye historial y sincronización de Windows. Otras aplicaciones locales pueden leer el portapapeles mientras contiene el secreto.
5. En **Conectar un cliente** selecciona el SDK o aplicación para consultar un ejemplo sin el secreto. En el cliente configura la URL base terminada en /v1, la clave Bearer y el ID exacto del modelo. Para acceso remoto usa HTTPS con nombre coincidente y una CA privada de confianza. No omitas la verificación TLS.

## Ejemplos sin secretos persistentes

En PowerShell usa una URL de tu perfil, por ejemplo la de loopback si el servidor es local. Evita guardar la clave en el historial o en el repositorio.

```powershell
$env:ALFRED_BASE_URL = 'http://127.0.0.1:8080/v1'
$env:ALFRED_MODEL = 'local/modelo'
$env:ALFRED_API_KEY = [Net.NetworkCredential]::new('', (Read-Host 'API Key' -AsSecureString)).Password
alfred-cli.cmd status
Invoke-RestMethod "$env:ALFRED_BASE_URL/models" -Headers @{Authorization="Bearer $env:ALFRED_API_KEY"}
```

Para curl con un shell POSIX, pasa la cabecera por la entrada estándar.

```sh
printf 'Authorization: Bearer %s\n' "$ALFRED_API_KEY" | curl --fail-with-body --header @- "$ALFRED_BASE_URL/models"
```

Con el SDK de OpenAI en Python se puede enviar una consulta.

```python
from openai import OpenAI
import os
api = OpenAI(base_url=os.environ["ALFRED_BASE_URL"], api_key=os.environ["ALFRED_API_KEY"])
print(api.chat.completions.create(model=os.environ["ALFRED_MODEL"],
      messages=[{"role":"user","content":"Hola"}]).choices[0].message.content)
```

Con JavaScript en Node.js utiliza el mismo entorno privado.

```js
import OpenAI from "openai"
const client = new OpenAI({ baseURL: process.env.ALFRED_BASE_URL, apiKey: process.env.ALFRED_API_KEY })
console.log((await client.models.list()).data.map(model => model.id))
```

En Studio u otra aplicación con proveedor compatible con OpenAI, selecciona proveedor externo, usa la URL base de Alfred, introduce la clave en el campo de autenticación y selecciona el ID público. El endpoint de generación es POST /v1/chat/completions. Una integración que solo tiene inference:execute debe conocer el ID de antemano. Si el cliente usa su propio almacén de CA, configura la cadena privada con las opciones de confianza de ese cliente.

## Operación

El catálogo permite buscar, filtrar y ordenar. Con acceso de lectura de consumo incluye solicitudes y tokens de las últimas 24 horas. La actividad utiliza el ID de la clave seleccionada. Las cuotas se comparten con sus claves anteriores tras rotar y se renuevan al comenzar el siguiente minuto, día o mes UTC. Los registros dependen de la retención del servidor. **Actividad** presenta consumo de 24 horas, 7 o 30 días o un intervalo de fechas personalizado, las 30 solicitudes más recientes del periodo y hasta 100 eventos de auditoría. Para editar o cambiar la seguridad usa otra credencial administradora completa. La revisión evita sobrescribir ediciones simultáneas. Actualiza antes de repetir una operación si se pierde la conexión. Suspender permite reactivar. Rotar invalida inmediatamente el token anterior y emite otro con nuevo ID sin reiniciar los límites. Revocar es definitivo y conserva la fila.

Un 401 indica credencial rechazada. Un 403 indica permisos insuficientes o una ACL incompatible. El catálogo puede ocultar modelos mediante 404. Un 409 requiere revisar el estado o la revisión. Un 429 corresponde a límites de uso. Un fallo antes de HTTP requiere comprobar conectividad, dirección y confianza TLS. Si pierdes la última vía de administración, usa la recuperación local de Server 1.0.7 con el servicio detenido.

Los ejemplos de SDK son guías de configuración. La prueba visual local se hizo en temas claro y oscuro con datos sintéticos. Quedan pendientes la matriz visual remota y la comprobación de cada integración externa.
