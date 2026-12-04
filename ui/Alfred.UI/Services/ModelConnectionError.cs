namespace Alfred.UI.Services;

internal static class ModelConnectionError
{
    public static string Describe(Exception error) => error switch
    {
        ServerApiException { Status: 401 } => "Configura una clave válida en Configuración → Conexión para consultar los modelos.",
        ServerApiException { Status: 403 } => "La clave no tiene permiso para consultar los modelos. Revisa los permisos en Configuración → Conexión.",
        HttpRequestException => "No se pudo conectar con Alfred Server. Comprueba que esté iniciado y revisa la URL en Configuración → Conexión.",
        OperationCanceledException => "El servidor tardó demasiado en responder. Revisa la conexión y vuelve a intentarlo.",
        _ => "No se pudieron consultar los modelos. Revisa Configuración → Conexión y vuelve a intentarlo."
    };
}
