# Alfred Desktop

Cliente WinUI independiente, .NET 11. Fuentes administradas y assets en `ui/Alfred.UI`; sin motor nativo ni fuentes de Server. Compilar con Visual Studio 2026 y el SDK 11.0.100 o compatible según global.json:

```powershell
./scripts/build-desktop.ps1 -VisualStudioRoot 'C:/Program Files/Microsoft Visual Studio/18/Community'
```

Los paquetes NuGet están fijados en el proyecto. No se requiere un checkout de Server para compilar. La conexión HTTP a Server se configura en runtime; migración de transporte en fase 11. El historial y preferencias pertenecen al cliente. La carpeta `H:` de referencia no es obligatoria: clone en una ruta local y ajuste la ubicación de Visual Studio. No se incorporó instalador, servicio ni motor embebido.

Licencia Apache 2.0 original en LICENSE.txt. Windows App SDK y Windows SDK BuildTools conservan sus licencias de paquetes. Los assets existentes y su historial se conservan. Extraído del commit original `df8137a3ac9d85e9c1ed4e543896b829eef14c82` con historia filtrada de UI.
