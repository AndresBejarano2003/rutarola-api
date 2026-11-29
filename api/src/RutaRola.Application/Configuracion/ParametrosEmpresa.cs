using System.Globalization;
using Microsoft.EntityFrameworkCore;
using RutaRola.Application.Comun;

namespace RutaRola.Application.Configuracion;

/// <summary>
/// Parámetros de <c>configuracion_sistema</c> de la empresa del contexto, leídos una vez por petición.
/// Un valor ausente o fuera de rango usa el del catálogo (<see cref="CatalogoConfiguracion"/>).
/// </summary>
public class ParametrosEmpresa(IBaseDatos db)
{
    private Dictionary<string, string>? valores;

    /// <summary>Día del mes en que vence la cuota de una factura sin programación de cobro.</summary>
    public Task<int> DiaLimitePagoAsync(CancellationToken ct = default) => EnteroAsync(CatalogoConfiguracion.DiaLimitePago, ct);

    /// <summary>Días antes del vencimiento de documentos y licencias en que pasan a "por vencer".</summary>
    public Task<int> DiasAlertaVencimientoAsync(CancellationToken ct = default) => EnteroAsync(CatalogoConfiguracion.DiasAlertaVencimiento, ct);

    /// <summary>¿Los acudientes pueden ver la ubicación en vivo del vehículo de su estudiante?</summary>
    public async Task<bool> AcudientesVenUbicacionAsync(CancellationToken ct = default) =>
        await EnteroAsync(CatalogoConfiguracion.AcudientesVenUbicacion, ct) == 1;

    /// <summary>¿En la recogida el acudiente ve la ubicación antes de que suba su estudiante (la ruta va por él)?</summary>
    public async Task<bool> AcudientesVenAntesDeRecogerAsync(CancellationToken ct = default) =>
        await EnteroAsync(CatalogoConfiguracion.AcudientesVenAntesDeRecoger, ct) == 1;

    /// <summary>0 = sin restricción, 1 = inhabilitado y no se recoge, 2 = inhabilitado pero se recoge con alerta.</summary>
    public Task<int> EstudiantesEnMoraAsync(CancellationToken ct = default) => EnteroAsync(CatalogoConfiguracion.EstudiantesEnMora, ct);

    private async Task<int> EnteroAsync(string clave, CancellationToken ct)
    {
        var parametro = CatalogoConfiguracion.Buscar(clave)!;
        valores ??= await db.ConfiguracionSistema.AsNoTracking().ToDictionaryAsync(c => c.Clave, c => c.Valor, ct);
        return valores.TryGetValue(clave, out var texto)
               && int.TryParse(texto, NumberStyles.Integer, CultureInfo.InvariantCulture, out var valor)
               && valor >= parametro.Minimo && valor <= parametro.Maximo
            ? valor
            : int.Parse(parametro.ValorPorDefecto, CultureInfo.InvariantCulture);
    }
}
