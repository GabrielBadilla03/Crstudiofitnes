namespace CrStudioFitnes.Models
{
    internal static class HorarioReservas
    {
        // Las fechas y horas del catálogo se guardan en hora local de Costa Rica.
        private static readonly TimeSpan DesfaseCostaRica = TimeSpan.FromHours(-6);

        internal static DateTime AhoraCostaRica =>
            DateTimeOffset.UtcNow.ToOffset(DesfaseCostaRica).DateTime;

        internal const string MensajeAnticipacion =
            "Las reservas deben realizarse con al menos 1 hora de anticipación.";

        internal static bool CumpleAnticipacion(DateTime fecha, TimeSpan hora, DateTime ahora) =>
            fecha.Date.Add(hora) >= ahora.AddHours(1);
    }
}
