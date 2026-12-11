using System.Text.Json;
using Finanzas.Api.Middlewares;
using Finanzas.Application.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Finanzas.Tests.Common;

public sealed class ExceptionMiddlewareTests
{
    [Theory]
    [InlineData(false, StatusCodes.Status500InternalServerError, "No pudimos completar la operación. Intenta de nuevo o contacta a soporte si el problema continúa.")]
    [InlineData(true, StatusCodes.Status503ServiceUnavailable, "El listado de facturas no está disponible. Contacta a soporte si el problema continúa.")]
    public async Task RespuestaConservaMensajeClaroYReferenciaEnEncabezado(bool dependencia, int codigo, string mensaje)
    {
        using var servicios = new ServiceCollection().AddLogging().BuildServiceProvider();
        var contexto = new DefaultHttpContext
        {
            TraceIdentifier = "referencia-de-prueba",
            RequestServices = servicios,
        };
        await using var contenido = new MemoryStream();
        contexto.Response.Body = contenido;
        Exception excepcion = dependencia
            ? new ExternalServiceUnavailableException(mensaje)
            : new InvalidOperationException("detalle técnico que solo debe ir al log");
        var middleware = new ExceptionMiddleware(_ => Task.FromException(excepcion),
            NullLogger<ExceptionMiddleware>.Instance);

        await middleware.InvokeAsync(contexto);

        Assert.Equal(codigo, contexto.Response.StatusCode);
        Assert.Equal("referencia-de-prueba", contexto.Response.Headers["X-Request-Id"].ToString());
        contenido.Position = 0;
        using var respuesta = await JsonDocument.ParseAsync(contenido);
        Assert.Equal(mensaje, respuesta.RootElement.GetProperty("message").GetString());
        Assert.Empty(respuesta.RootElement.GetProperty("errors").EnumerateArray());
        Assert.DoesNotContain("referencia-de-prueba", respuesta.RootElement.GetRawText());
    }
}
