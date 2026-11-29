using System.Collections.Concurrent;

namespace RutaRola.Application.Autenticacion;

/// <summary>
/// Bloqueo temporal por USUARIO (además del límite por IP del API): tras <see cref="Maximo"/> contraseñas equivocadas
/// para el mismo usuario escrito en <see cref="Ventana"/>, se rechaza durante <see cref="Bloqueo"/> aunque la contraseña
/// sea correcta. Frena a quien prueba contraseñas de una cuenta desde muchas IP. Cuenta el texto escrito, exista o no
/// el usuario, así el bloqueo no revela qué usuarios existen. En memoria (el API corre en una instancia).
/// </summary>
public class IntentosFallidos(TimeProvider reloj)
{
    public const int Maximo = 8;
    public static readonly TimeSpan Ventana = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan Bloqueo = TimeSpan.FromMinutes(15);
    public const string Mensaje = "Demasiados intentos fallidos con este usuario. Espera 15 minutos e intenta de nuevo.";

    private sealed record Registro(int Fallos, DateTime Desde, DateTime? BloqueadoHasta);

    private readonly ConcurrentDictionary<string, Registro> registros = new();
    private DateTime Ahora => reloj.GetUtcNow().UtcDateTime;

    public bool Bloqueado(string usuario) =>
        registros.TryGetValue(usuario, out var r) && r.BloqueadoHasta is { } hasta && hasta > Ahora;

    public void Fallo(string usuario)
    {
        var ahora = Ahora;
        registros.AddOrUpdate(
            usuario,
            _ => new Registro(1, ahora, null),
            (_, r) =>
            {
                var vigente = ahora - r.Desde <= Ventana ? r : new Registro(0, ahora, null);
                var fallos = vigente.Fallos + 1;
                return new Registro(fallos, vigente.Desde, fallos >= Maximo ? ahora + Bloqueo : null);
            });
        // Limpieza ocasional para que el diccionario no crezca sin fin.
        if (registros.Count > 10_000)
        {
            foreach (var (clave, r) in registros)
            {
                if (ahora - r.Desde > Ventana && (r.BloqueadoHasta is null || r.BloqueadoHasta < ahora))
                {
                    registros.TryRemove(clave, out _);
                }
            }
        }
    }

    public void Exito(string usuario) => registros.TryRemove(usuario, out _);
}
