namespace RutaRola.Application.Configuracion;

/// <summary>Parámetro de <c>configuracion_sistema</c>: solo se aceptan las claves de este catálogo.</summary>
public record ParametroConfiguracion(string Clave, string Descripcion, string ValorPorDefecto, int Minimo, int Maximo);

public static class CatalogoConfiguracion
{
    public const string DiaLimitePago = "finanzas.dia_limite_pago";
    public const string DiasAlertaVencimiento = "alertas.dias_vencimiento";
    /// <summary>1 = los acudientes ven en el portal la ubicación en vivo del vehículo; 0 = solo el estado y la hora de inicio.</summary>
    public const string AcudientesVenUbicacion = "gps.acudientes_ven_ubicacion";
    /// <summary>1 = los acudientes de la empresa pueden unir su cuenta con la de otra empresa de transporte (Mi cuenta).</summary>
    /// <summary>
    /// 1 = (con <see cref="AcudientesVenUbicacion"/> activo) en la RECOGIDA el acudiente ve la ubicación mientras la ruta va
    /// por su estudiante a la casa; 0 = solo desde que el estudiante sube al vehículo.
    /// </summary>
    public const string AcudientesVenAntesDeRecoger = "gps.acudientes_ven_antes_de_recoger";
    /// <summary>0 = sin restricción; 1 = el estudiante con una cuota vencida queda inhabilitado y NO se recoge; 2 = inhabilitado pero sale en el recorrido con una alerta.</summary>
    public const string EstudiantesEnMora = "operacion.estudiantes_en_mora";
    public const string AcudientesUnenCuentas = "portal.acudientes_unen_cuentas";

    public static readonly IReadOnlyList<ParametroConfiguracion> Parametros =
    [
        new(DiaLimitePago, "Día del mes en que vence la cuota cuando la factura no tiene programación (por defecto 5).", "5", 1, 31),
        new(DiasAlertaVencimiento, "Días antes del vencimiento de documentos y licencias en que se avisa (por defecto 30).", "30", 1, 120),
        new(AcudientesVenUbicacion, "Los acudientes ven en su portal la ubicación en vivo del vehículo mientras su ruta va en camino. Si se desactiva, solo ven el estado del estudiante y la hora en que inició el recorrido; el administrador sigue viendo el monitoreo completo.", "1", 0, 1),
        new(AcudientesVenAntesDeRecoger, "Si los acudientes ven la ubicación: en la recogida también la ven mientras la ruta va por su estudiante a la casa. Si se desactiva, solo la ven desde que su estudiante sube al vehículo.", "1", 0, 1),
        new(EstudiantesEnMora, "Qué pasa con el estudiante que tiene una cuota vencida: 0 = nada, sigue normal; 1 = queda inhabilitado por falta de pago (no se puede agregar a rutas y no se recoge hasta registrar el pago); 2 = queda inhabilitado pero sigue en el recorrido con una alerta para el conductor y la monitora.", "0", 0, 2),
        new(AcudientesUnenCuentas, "Los acudientes pueden unir su cuenta de esta empresa con la de otra empresa de transporte que use RutaRola, para ver a todos sus estudiantes con un solo usuario. Cada empresa sigue viendo solo sus propios datos.", "1", 0, 1),
    ];

    public static ParametroConfiguracion? Buscar(string clave) => Parametros.FirstOrDefault(p => p.Clave == clave);
}
