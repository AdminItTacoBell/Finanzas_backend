namespace Finanzas.Application.Liquidaciones;

public sealed class FacturaSatNoDisponibleException(string mensaje) : Exception(mensaje);
