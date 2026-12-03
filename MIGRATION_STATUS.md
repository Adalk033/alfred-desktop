# Migración de Desktop — 2026-12-03

Extracción y cliente local implementados. Desktop .NET 11 compila sin fuentes nativas de Server; conversa por Bearer JSON/SSE y mantiene sus datos/DPAPI, personalidad, memoria, documentos y preferencias. La API administrativa gestiona modelos, descargas, claves y recursos según permisos.

Validación: build exit 0; contrato local 5/5; migración real aislada de 60 conversaciones, 122 mensajes y 7 ajustes; perfil original sin cambios y cero modelos copiados. QA visual y comprobación de lectura/sugerencias sin cambios persistentes en Server: `docs/QA.md` y `docs/evidence/`. El cierre de UI deja vivo al Server compartido.

Contrato cruzado local 10/10 con SDK oficial y CLI, en evidencia de `alfred-server`. La fase 11 global permanece PARTIAL por límites de calidad autónoma de Nexus y TLS entre hosts no ejecutado; informe completo en `docs/architecture/FINAL_REPORT.md` de Server y del original. OpenRouter completo aplazado por el usuario. No se activa el perfil real ni se añade instalador, servicio o fase 12. Guías manuales: `docs/CONNECTION.md` y `docs/MIGRATION.md`.
