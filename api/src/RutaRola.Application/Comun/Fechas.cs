namespace RutaRola.Application.Comun;

/// <summary>La operación es en Colombia (UTC−5, sin horario de verano): "hoy" es la fecha local.</summary>
public static class Fechas
{
    public static readonly TimeSpan DesfaseColombia = TimeSpan.FromHours(-5);

    public static DateOnly Hoy(TimeProvider reloj) => DateOnly.FromDateTime(reloj.GetUtcNow().ToOffset(DesfaseColombia).DateTime);

    /// <summary>Hora actual en Colombia.</summary>
    public static TimeOnly HoraColombia(TimeProvider reloj) => TimeOnly.FromDateTime(reloj.GetUtcNow().ToOffset(DesfaseColombia).DateTime);

    private static readonly string[] Meses = ["ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sept", "oct", "nov", "dic"];

    /// <summary><c>5 nov 2026</c>, como <c>fechaCorta</c> del frontend.</summary>
    public static string Corta(DateOnly fecha) => $"{fecha.Day} {Meses[fecha.Month - 1]} {fecha.Year}";

    /// <summary>
    /// Momento UTC en hora de Colombia para correos y textos: <c>2 dic 2026, 12:04 a. m.</c> (como <c>fecha … 'short'</c> del
    /// frontend con <c>es-CO</c>), sin depender de la cultura del servidor.
    /// </summary>
    public static string FechaHora(DateTime utc)
    {
        var local = DateTime.SpecifyKind(utc, DateTimeKind.Utc).Add(DesfaseColombia);
        var hora = local.Hour % 12 == 0 ? 12 : local.Hour % 12;
        return $"{Corta(DateOnly.FromDateTime(local))}, {hora}:{local.Minute:00} {(local.Hour < 12 ? "a. m." : "p. m.")}";
    }

    /// <summary><c>nov 2026</c>, como <c>nombrePeriodo</c> corto del frontend.</summary>
    public static string MesCorto(DateOnly periodo) => $"{Meses[periodo.Month - 1]} {periodo.Year}";
}
