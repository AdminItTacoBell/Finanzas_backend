using Finanzas.Application.Catalogos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[Route("api/finanzas/tipos-documento-no-fiscal")]
public sealed class TiposDocumentoNoFiscalController(ICatalogosLiquidaciones catalogos, IAuthorizationService autorizacion)
    : CatalogoLiquidacionesController<TipoDocumentoNoFiscalItem, TipoDocumentoNoFiscalCambio>(catalogos, autorizacion)
{
    protected override CatalogoLiquidacion Catalogo => CatalogoLiquidacion.TiposDocumentoNoFiscal;
    protected override string Permiso => "finanzas.tipos-documento-no-fiscal";

    protected override TipoDocumentoNoFiscalItem Mapear(CatalogoRegistro registro) =>
        new(registro.Id, registro.Codigo!, registro.Nombre, registro.Descripcion, registro.Estado);

    protected override CatalogoCambio Mapear(TipoDocumentoNoFiscalCambio cambio) =>
        new(cambio.Nombre, cambio.Descripcion, cambio.Codigo);
}
