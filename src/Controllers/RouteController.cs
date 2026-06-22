using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using DroneKurye.Services;

namespace DroneKurye.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class RouteController : ControllerBase
{
    private readonly IDroneSimulationService _sim;
    public RouteController(IDroneSimulationService sim) => _sim = sim;

    public class RouteRequest
    {
        public List<double[]> Path { get; set; } = new();
        public bool IsReturnToDepot { get; set; } = false;
    }

    [HttpPost("set")]
    public IActionResult SetRoute([FromBody] RouteRequest req)
    {
        _sim.SetVehicleRoute(req.Path, req.IsReturnToDepot);
        return Ok(new { message = "Route set.", points = req.Path.Count, isDepot = req.IsReturnToDepot });
    }
}
