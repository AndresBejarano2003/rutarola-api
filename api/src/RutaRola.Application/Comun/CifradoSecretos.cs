using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace RutaRola.Application.Comun;

/// <summary>
/// Sección <c>Cifrado</c>: <c>Clave</c> = 32 bytes en base64 (<c>openssl rand -base64 32</c>), SOLO en variables de entorno.
/// Cifra en la base de datos los secretos que entregan las empresas (llaves de su pasarela de pagos). Si se pierde o se
/// cambia, esos secretos ya no se pueden leer y cada empresa debe volver a escribirlos.
/// </summary>
public class OpcionesCifrado
{
    public const string Seccion = "Cifrado";
    public string Clave { get; set; } = "";
}

/// <summary>AES-256-GCM: <c>v1:</c> + base64(nonce de 12 bytes + etiqueta de 16 + texto cifrado).</summary>
public class CifradoSecretos(IOptions<OpcionesCifrado> opciones)
{
    private const string Prefijo = "v1:";

    private byte[]? Clave
    {
        get
        {
            try
            {
                var clave = Convert.FromBase64String(opciones.Value.Clave.Trim());
                return clave.Length == 32 ? clave : null;
            }
            catch (FormatException)
            {
                return null;
            }
        }
    }

    /// <summary>false = falta <c>Cifrado:Clave</c> (o no son 32 bytes): no se pueden guardar secretos.</summary>
    public bool Disponible => Clave is not null;

    public string Cifrar(string texto)
    {
        var clave = Clave ?? throw new ErrorNegocio(
            "El servidor no tiene configurada la clave de cifrado (Cifrado__Clave). Pídele al equipo de RutaRola que la configure.", CodigoError.Validacion);
        var plano = Encoding.UTF8.GetBytes(texto);
        var resultado = new byte[12 + 16 + plano.Length];
        var nonce = resultado.AsSpan(0, 12);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(clave, 16);
        aes.Encrypt(nonce, plano, resultado.AsSpan(28), resultado.AsSpan(12, 16));
        return Prefijo + Convert.ToBase64String(resultado);
    }

    /// <summary>null si está vacío, la clave falta o cambió (el dato no se puede leer).</summary>
    public string? Descifrar(string? cifrado)
    {
        if (string.IsNullOrEmpty(cifrado) || !cifrado.StartsWith(Prefijo, StringComparison.Ordinal) || Clave is not { } clave) return null;
        try
        {
            var datos = Convert.FromBase64String(cifrado[Prefijo.Length..]);
            if (datos.Length < 28) return null;
            var plano = new byte[datos.Length - 28];
            using var aes = new AesGcm(clave, 16);
            aes.Decrypt(datos.AsSpan(0, 12), datos.AsSpan(28), datos.AsSpan(12, 16), plano);
            return Encoding.UTF8.GetString(plano);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return null;
        }
    }
}
