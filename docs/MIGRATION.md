# Migración y rollback

Cerrar el cliente antiguo antes de migrar evita una segunda escritura posterior al snapshot. No cerrar ni borrar bases manualmente. Ejecutar con Python 3.12+ y el mismo usuario Windows que usará Desktop:

```powershell
python scripts/migrate-profile.py --database "$env:APPDATA/Alfred/db/alfred.db" --destination "$env:APPDATA/AlfredDesktop" --legacy-key-file "$env:APPDATA/Alfred/data/secret.key"
```

Omitir `--legacy-key-file` solo para bases sin registros cifrados. `--preferences` permite conservar el JSON de preferencias de UI anterior. No se pasan claves por argumentos: el argumento apunta al archivo existente. Si falta una unidad H: o el perfil, seleccionar la ruta real de origen; no generar una base vacía en su lugar.

Para las preferencias del perfil de referencia añade `--preferences "$env:LOCALAPPDATA/Alfred/preferences.json"`. Los JSON con BOM se admiten. La prueba real en un destino aislado recuperó 60 conversaciones, 122 mensajes y 7 ajustes, verificando que el SHA-256 de la base original no cambió; evidencia en `evidence/phase11-real-profile-verification.json`. No se activó ese destino como perfil de producción.

La herramienta abre SQLite en modo lectura, usa backup online y quick_check, mantiene snapshot y SHA256 bajo `legacy/`, y exporta tablas del cliente en un blob DPAPI del usuario. Un manifest identifica imports por contenido para repetir sin duplicación. Backup corrupto bloquea la repetición. No copia modelos, no cambia la base ni claves originales. Un ACL protegido restringe el destino al usuario y SYSTEM. DPAPI usa scope de usuario, sin LOCAL_MACHINE, conforme a [CryptProtectData](https://learn.microsoft.com/windows/win32/api/dpapi/nf-dpapi-cryptprotectdata); no constituye un respaldo portable entre equipos. Conservar también el perfil original y su clave para recuperación.

Desktop importa únicamente al almacén local: conversaciones, memoria, preferencias y parámetros por solicitud. Los formatos legacy cifrados se descifran localmente con la clave protegida; no se envían al servidor. Servidor conserva registro de GGUF, claves API nuevas y usage en su propio directorio. No se reutiliza el token de sesión antiguo. Registrar GGUF existentes mediante import aprobado conserva archivos originales en su ubicación; no moverlos a Desktop ni duplicarlos.

Rollback: cerrar Desktop nuevo, conservar su directorio completo y volver al binario original con su perfil original intacto. No sobrescribir la base original desde el export. Para restaurar un snapshot a otra ruta, verificar SHA256 del manifest y quick_check antes de abrirlo con el cliente antiguo; mantener su clave correspondiente. No ejecutar dos servidores con el mismo directorio de datos. Nunca exportar/importar claves nuevas en texto plano.
