using Microsoft.AspNetCore.Mvc;

namespace PruebaTecnicaInnova.Test.Infrastructure;

// Controlador solo de pruebas: permite que un segmento de texto libre llegue
// al manejador global a través del pipeline real. La API solo lo carga en las
// pruebas que añaden este ensamblado como parte de la aplicación.
[ApiController]
[Route("pruebas/segmento")]
public sealed class ArbitrarySegmentController : ControllerBase
{
    [HttpGet("{valor}")]
    public IActionResult Fail(string valor) =>
        throw new InvalidOperationException("fallo");
}
