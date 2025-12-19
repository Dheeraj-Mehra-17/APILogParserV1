// Services/IApiLogParserService.cs
using ApiLogParser.Models;
using System.Collections.Generic;

namespace ApiLogParser.Services
{
    public interface IApiLogParserService
    {
        Task<ParseResult> ParseLogDirectoryAsync(string directoryPath, string outputDir, CustomPatterns patterns);
        Task<List<ApiExecution>> SearchExecutionsAsync(SearchRequest request);
        Task<Dictionary<string, ApiStatistics>> GetStatisticsAsync();
        Task<List<string>> GetAvailableApisAsync();
        Task<List<string>> GetSourceFilesAsync();
    }

    public class ParseResult
    {
        public bool Success { get; set; }
        public int FilesProcessed { get; set; }
        public int TotalApisFound { get; set; }
        public int TotalExecutions { get; set; }
        public string OutputDirectory { get; set; }
        public List<string> ProcessedFiles { get; set; } = new List<string>();
        public string ErrorMessage { get; set; }
    }
}