using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Weather_Agg.Services.Model.Data;
using Weather_Agg.Services.Service;

namespace Weather_Agg.Controllers
{
    [Route(template: "api/[controller]")]
    [ApiController]
    public class WeatherAggregationController : ControllerBase
    {
        private readonly IWeatherAggregationService _weatherAggregationService;

        public WeatherAggregationController(IWeatherAggregationService weatherAggregationService)
        {
            _weatherAggregationService = weatherAggregationService;
        }

        // GET: HomeController
        [HttpGet]
        public IEnumerable<string> Get()
        {
            return new string[] { "value1", "value2" };
        }

        // POST: HomeController/Create
        [HttpPost]
        [Authorize]
        [Consumes("application/json")]
        public async Task<IActionResult> Post([FromBody] IEnumerable<WeatherStation> request)
        {
            if(request == null)
            {
                return BadRequest("Invalid request data");
            }

            if (request.Count() == 0)
            {
                return BadRequest("No data provided");
            }

            return Ok(await _weatherAggregationService.UpdateTemperatures(request));
        }
    }
}
