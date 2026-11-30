using System.Collections.Concurrent;
using RutaRola.Application.Suscripciones;

namespace RutaRola.Tests.Infraestructura;

/// <summary>
/// Wompi de mentiras para las pruebas (no sale a internet): una llave pública con <c>valida</c> existe como comercio
/// "Transportes de Prueba"; las transacciones que consulta el servidor se registran en <see cref="Transacciones"/>.
/// </summary>
public sealed class PasarelaPrueba : IPasarelaPagos
{
    public static readonly ConcurrentDictionary<string, TransaccionPasarela> Transacciones = new();

    public Task<TransaccionPasarela?> ConsultarAsync(string idTransaccion, CancellationToken ct) =>
        Task.FromResult(Transacciones.GetValueOrDefault(idTransaccion));

    public Task<TransaccionPasarela?> ConsultarAsync(string llavePublica, string idTransaccion, CancellationToken ct) =>
        Task.FromResult(Transacciones.GetValueOrDefault(idTransaccion));

    public Task<string?> ComercioAsync(string llavePublica, CancellationToken ct) =>
        Task.FromResult(llavePublica.Contains("valida", StringComparison.Ordinal) ? "Transportes de Prueba" : null);
}
