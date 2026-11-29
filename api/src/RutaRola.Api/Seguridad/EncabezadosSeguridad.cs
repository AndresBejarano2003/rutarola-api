namespace RutaRola.Api.Seguridad;

/// <summary>
/// Encabezados de seguridad en todas las respuestas del API: el navegador no adivina tipos de contenido, ninguna
/// página puede meter el API en un marco (clickjacking), no se filtra la URL de origen y, fuera de desarrollo, solo
/// se habla por HTTPS (HSTS). Las respuestas JSON llevan una CSP que no permite cargar nada; la documentación
/// (/docs, /openapi) la omite porque Scalar carga sus scripts.
/// </summary>
public static class EncabezadosSeguridad
{
    public static IApplicationBuilder UseEncabezadosSeguridad(this IApplicationBuilder app, bool https) => app.Use(async (http, siguiente) =>
    {
        http.Response.OnStarting(() =>
        {
            var h = http.Response.Headers;
            h.XContentTypeOptions = "nosniff";
            h.XFrameOptions = "DENY";
            h["Referrer-Policy"] = "no-referrer";
            h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
            h["Cross-Origin-Opener-Policy"] = "same-origin";
            var ruta = http.Request.Path;
            if (!ruta.StartsWithSegments("/docs") && !ruta.StartsWithSegments("/openapi"))
            {
                h.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
            }
            if (https)
            {
                h.StrictTransportSecurity = "max-age=31536000; includeSubDomains";
            }
            return Task.CompletedTask;
        });
        await siguiente(http);
    });
}
