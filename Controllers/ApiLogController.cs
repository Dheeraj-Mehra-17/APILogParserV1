// Controllers/ApiLogController.cs
using Microsoft.AspNetCore.Mvc;
using ApiLogParser.Models;
using ApiLogParser.Services;
using System.Threading.Tasks;

namespace ApiLogParser.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class ApiLogController : ControllerBase
    {
        private readonly IApiLogParserService _parserService;

        public ApiLogController(IApiLogParserService parserService)
        {
            _parserService = parserService;
        }

        [HttpPost("parse")]
        public async Task<IActionResult> ParseLogs([FromBody] ParseRequest request)
        {
            var result = await _parserService.ParseLogDirectoryAsync(
                request.DirectoryPath,
                request.OutputDirectory,
                request.CustomPatterns
            );
            
            if (!result.Success)
                return BadRequest(new { error = result.ErrorMessage });
            
            return Ok(result);
        }

        [HttpPost("search")]
        public async Task<IActionResult> SearchExecutions([FromBody] SearchRequest request)
        {
            var results = await _parserService.SearchExecutionsAsync(request);
            return Ok(results);
        }

        [HttpGet("statistics")]
        public async Task<IActionResult> GetStatistics()
        {
            var stats = await _parserService.GetStatisticsAsync();
            return Ok(stats);
        }

        [HttpGet("apis")]
        public async Task<IActionResult> GetAvailableApis()
        {
            var apis = await _parserService.GetAvailableApisAsync();
            return Ok(apis);
        }

        [HttpGet("files")]
        public async Task<IActionResult> GetSourceFiles()
        {
            var files = await _parserService.GetSourceFilesAsync();
            return Ok(files);
        }

        [HttpPost("clear")]
        public IActionResult ClearCache()
        {
            // Clear in-memory cache if using
            return Ok(new { message = "Cache cleared" });
        }
    }
}