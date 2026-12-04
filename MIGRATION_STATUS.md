# Migración de Desktop — 2026-12-03

Extracción y cliente local implementados. Desktop .NET 11 compila sin fuentes nativas de Server; conversa por Bearer JSON/SSE y mantiene sus datos/DPAPI, personalidad, memoria, documentos y preferencias. La API administrativa gestiona modelos, descargas, claves y recursos según permisos.

Validación: build exit 0; contrato local 5/5; migración real aislada de 60 conversaciones, 122 mensajes y 7 ajustes; perfil original sin cambios y cero modelos copiados. QA visual y comprobación de lectura/sugerencias sin cambios persistentes en Server: `docs/QA.md` y `docs/evidence/`. El cierre de UI deja vivo al Server compartido.

Contrato cruzado local 10/10 con SDK oficial y CLI, en evidencia de `alfred-server`. La fase 11 global permanece PARTIAL por límites de calidad autónoma de Nexus y TLS entre hosts no ejecutado; informe completo en `docs/architecture/FINAL_REPORT.md` de Server y del original. OpenRouter completo aplazado por el usuario. No se activa el perfil real. Guías manuales: `docs/CONNECTION.md` y `docs/MIGRATION.md`.

Ampliación posterior autorizada: el usuario solicitó setup.exe de Desktop y Server. `installer.ps1` genera el instalador independiente de Desktop, autocontenido, por usuario, con entrada propia de Windows y desinstalador. No incorpora Server ni modifica perfiles/modelos existentes. Guía `docs/INSTALLATION.md`; evidencia `docs/installer-evidence/`. No se añade servicio ni publicación remota. Los resultados históricos de fases 1–11 mantienen su alcance original.

Parches posteriores: 1.0.1 contiene el manejo de errores al abrir modelos/selector; se reprodujo el cierre 0xc000027b al recibir 401. La validación visual posterior quedó interrumpida por Esc. 1.0.2 corrige el ID obligatorio omitido en ambas importaciones de GGUF mediante un único método del cliente. Prueba de servicios reales de Desktop contra Server aislado: 7/7, ambos GGUF con hashes originales, idempotencia y rechazo de raíz no autorizada; contrato local 5/5. Véase `docs/RELEASE_NOTES.md`. El Server instalado no se modifica.

1.0.3 añade Renombrar y nombres legibles del GGUF en catálogo/selector. Preferencias locales DPAPI por URL+ID; 7/7 contrato local y 9/9 contra Server real aislado, incluidos registro intacto y hashes de ambos GGUF. Setup de actualización solo de Desktop; sin cambios de Server. Detalles y alcance de pruebas en RELEASE_NOTES.

1.0.4 añade una sección Servidor independiente del chat: estado global, modelo residente de otros clientes, carga/liberación y política idle compartida, por API existente y con scopes administrativos. 12/12 contra Server CPU real y 7/7 locales; producción/GPU intactas. Actualización solo de Desktop; guía `docs/SERVER_ADMIN.md`.
