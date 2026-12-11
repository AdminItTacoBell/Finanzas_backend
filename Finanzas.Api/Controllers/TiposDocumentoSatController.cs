using Finanzas.Application.Catalogos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[Route("api/finanzas/tipos-documento-sat")]
public sealed class TiposDocumentoSatController(ICatalogosLiquidaciones catalogos, IAuthorizationService autorizacion)
    : CatalogoLiquidacionesController<TipoDocumentoSatItem, TipoDocumentoSatCambio>(catalogos, autorizacion)
{
    protected override CatalogoLiquidacion Catalogo => CatalogoLiquidacion.TiposDocumentoSat;
    protected override string Permiso => "finanzas.tipos-documento-sat";

    protected override TipoDocumentoSatItem Mapear(CatalogoRegistro registro) =>
        new(registro.Id, registro.Codigo!, registro.Nombre, registro.Descripcion, registro.Estado);

    protected override CatalogoCambio Mapear(TipoDocumentoSatCambio cambio) =>
        new(cambio.Nombre, cambio.Descripcion, cambio.Codigo);
}
