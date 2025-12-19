using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Extensions.Caching.Memory;
using ApiLogParser.Models;

namespace ApiLogParser.Services
{
    public class ApiLogParserService : IApiLogParserService
    {
        private readonly IMemoryCache _cache;
        private static readonly ConcurrentDictionary<string, List<ApiExecution>> _executions = new();
        
        // Default patterns
        private static readonly Regex StartPattern = new(@"(\d{2}/\d{2}/\d{4} \d{2}:\d{2}:\d{2}\.\d{3})\s+(\d+)\s+ClientThread - thread ID is 0x([a-fA-F0-9]+)", RegexOptions.Compiled);
        private static readonly Regex EndPattern = new(@"(\d{2}/\d{2}/\d{4} \d{2}:\d{2}:\d{2}\.\d{3})\s+(\d+)\s+Thread Exiting - \[SVC\] (\w+) took \[Time\] ([\d.]+) seconds", RegexOptions.Compiled);

        public ApiLogParserService(IMemoryCache cache)
        {
            _cache = cache;
        }

        public async Task<ParseResult> ParseLogDirectoryAsync(string directoryPath, string outputDir, CustomPatterns patterns)
        {
            var result = new ParseResult();
            
            try
            {
                if (!Directory.Exists(directoryPath))
                {
                    result.ErrorMessage = $"Directory not found: {directoryPath}";
                    result.Success = false;
                    return result;
                }

                // Create output directory
                if (!Directory.Exists(outputDir))
                    Directory.CreateDirectory(outputDir);

                // Get all log files
                var logFiles = Directory.GetFiles(directoryPath, "*.txt")
                    .Concat(Directory.GetFiles(directoryPath, "*.log"))
                    .ToList();

                result.FilesProcessed = logFiles.Count;
                
                // Compile custom patterns
                var errorRegex = string.IsNullOrEmpty(patterns.ErrorPattern) ? null : new Regex(patterns.ErrorPattern, RegexOptions.IgnoreCase);
                var warningRegex = string.IsNullOrEmpty(patterns.WarningPattern) ? null : new Regex(patterns.WarningPattern, RegexOptions.IgnoreCase);
                var dbRegex = string.IsNullOrEmpty(patterns.DatabasePattern) ? null : new Regex(patterns.DatabasePattern, RegexOptions.IgnoreCase);
                var perfRegex = string.IsNullOrEmpty(patterns.PerformancePattern) ? null : new Regex(patterns.PerformancePattern);

                // Process each file
                foreach (var filePath in logFiles)
                {
                    var fileExecutions = await ParseSingleFileAsync(filePath, errorRegex, warningRegex, dbRegex, perfRegex);
                    
                    // Add to global collection
                    foreach (var execution in fileExecutions)
                    {
                        if (!_executions.ContainsKey(execution.ApiName))
                            _executions[execution.ApiName] = new List<ApiExecution>();
                        
                        _executions[execution.ApiName].Add(execution);
                        result.TotalExecutions++;
                    }
                    
                    result.ProcessedFiles.Add(Path.GetFileName(filePath));
                    
                    // Write to separate API files
                    await WriteApiLogsToFile(fileExecutions, outputDir, Path.GetFileName(filePath));
                }

                result.TotalApisFound = _executions.Count;
                result.OutputDirectory = Path.GetFullPath(outputDir);
                result.Success = true;
            }
            catch (Exception ex)
            {
                result.ErrorMessage = ex.Message;
                result.Success = false;
            }

            return result;
        }

        private async Task<List<ApiExecution>> ParseSingleFileAsync(
            string filePath, 
            Regex errorRegex, 
            Regex warningRegex, 
            Regex dbRegex, 
            Regex perfRegex)
        {
            var executions = new List<ApiExecution>();
            var lines = await File.ReadAllLinesAsync(filePath);
            
            var currentThreads = new Dictionary<string, List<string>>(); // threadId -> lines
            var apiStartTimes = new Dictionary<string, string>(); // threadId -> start time
            
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                
                // Check for API start
                var startMatch = StartPattern.Match(line);
                if (startMatch.Success)
                {
                    var timestamp = startMatch.Groups[1].Value;
                    var pid = startMatch.Groups[2].Value;
                    var threadHex = startMatch.Groups[3].Value;
                    var threadId = $"{pid}_0x{threadHex}";
                    
                    currentThreads[threadId] = new List<string> { line };
                    apiStartTimes[threadId] = timestamp;
                    continue;
                }
                
                // Check for API end
                var endMatch = EndPattern.Match(line);
                if (endMatch.Success)
                {
                    var timestamp = endMatch.Groups[1].Value;
                    var pid = endMatch.Groups[2].Value;
                    var apiName = endMatch.Groups[3].Value;
                    var execTime = double.Parse(endMatch.Groups[4].Value);
                    var threadId = $"{pid}_0x{FindThreadHex(pid, currentThreads.Keys)}";
                    
                    if (currentThreads.TryGetValue(threadId, out var threadLines))
                    {
                        var execution = new ApiExecution
                        {
                            ApiName = apiName,
                            ThreadId = threadId,
                            StartTime = apiStartTimes.GetValueOrDefault(threadId),
                            EndTime = timestamp,
                            ExecutionTimeSeconds = execTime,
                            SourceFile = Path.GetFileName(filePath),
                            LogLines = new List<string>(threadLines) { line }
                        };
                        
                        // Analyze lines for patterns
                        foreach (var logLine in execution.LogLines)
                        {
                            if (errorRegex?.IsMatch(logLine) == true)
                                execution.ErrorLines.Add(logLine);
                            
                            if (warningRegex?.IsMatch(logLine) == true)
                                execution.WarningLines.Add(logLine);
                            
                            if (dbRegex?.IsMatch(logLine) == true)
                                execution.DatabaseLines.Add(logLine);
                        }
                        
                        executions.Add(execution);
                        
                        // Clean up
                        currentThreads.Remove(threadId);
                        apiStartTimes.Remove(threadId);
                    }
                    continue;
                }
                
                // Add line to all active threads
                foreach (var threadId in currentThreads.Keys.ToList())
                {
                    currentThreads[threadId].Add(line);
                }
            }
            
            return executions;
        }

        public async Task<List<ApiExecution>> SearchExecutionsAsync(SearchRequest request)
        {
            var allExecutions = _executions.Values.SelectMany(x => x).ToList();
            var query = allExecutions.AsQueryable();
            
            // Apply filters
            if (!string.IsNullOrEmpty(request.ApiName))
                query = query.Where(e => e.ApiName.Contains(request.ApiName, StringComparison.OrdinalIgnoreCase));
            
            if (!string.IsNullOrEmpty(request.ThreadId))
                query = query.Where(e => e.ThreadId.Contains(request.ThreadId, StringComparison.OrdinalIgnoreCase));
            
            if (request.MinExecutionTime.HasValue)
                query = query.Where(e => e.ExecutionTimeSeconds >= request.MinExecutionTime.Value);
            
            if (request.MaxExecutionTime.HasValue)
                query = query.Where(e => e.ExecutionTimeSeconds <= request.MaxExecutionTime.Value);
            
            if (request.HasErrors.HasValue)
                query = query.Where(e => e.HasErrors == request.HasErrors.Value);
            
            if (request.HasWarnings.HasValue)
                query = query.Where(e => e.HasWarnings == request.HasWarnings.Value);
            
            if (!string.IsNullOrEmpty(request.SourceFile))
                query = query.Where(e => e.SourceFile.Contains(request.SourceFile, StringComparison.OrdinalIgnoreCase));
            
            if (request.StartDate.HasValue)
                query = query.Where(e => DateTime.Parse(e.StartTime) >= request.StartDate.Value);
            
            if (request.EndDate.HasValue)
                query = query.Where(e => DateTime.Parse(e.EndTime) <= request.EndDate.Value);
            
            if (!string.IsNullOrEmpty(request.CustomRegex))
            {
                var customRegex = new Regex(request.CustomRegex, RegexOptions.IgnoreCase);
                query = query.Where(e => e.LogLines.Any(line => customRegex.IsMatch(line)));
            }
            
            // Apply sorting
            query = request.SortBy?.ToLower() switch
            {
                "threadid" => request.SortDescending ? 
                    query.OrderByDescending(e => e.ThreadId) : 
                    query.OrderBy(e => e.ThreadId),
                "starttime" => request.SortDescending ? 
                    query.OrderByDescending(e => e.StartTime) : 
                    query.OrderBy(e => e.StartTime),
                "endtime" => request.SortDescending ? 
                    query.OrderByDescending(e => e.EndTime) : 
                    query.OrderBy(e => e.EndTime),
                "apiname" => request.SortDescending ? 
                    query.OrderByDescending(e => e.ApiName) : 
                    query.OrderBy(e => e.ApiName),
                _ => request.SortDescending ? 
                    query.OrderByDescending(e => e.ExecutionTimeSeconds) : 
                    query.OrderBy(e => e.ExecutionTimeSeconds)
            };
            
            return query.ToList();
        }

        public Task<Dictionary<string, ApiStatistics>> GetStatisticsAsync()
        {
            var stats = new Dictionary<string, ApiStatistics>();
            
            foreach (var kvp in _executions)
            {
                var apiName = kvp.Key;
                var executions = kvp.Value;
                
                var apiStats = new ApiStatistics
                {
                    ApiName = apiName,
                    TotalCalls = executions.Count,
                    AverageExecutionTime = executions.Average(e => e.ExecutionTimeSeconds),
                    MaxExecutionTime = executions.Max(e => e.ExecutionTimeSeconds),
                    MinExecutionTime = executions.Min(e => e.ExecutionTimeSeconds),
                    ErrorCount = executions.Count(e => e.HasErrors),
                    WarningCount = executions.Count(e => e.HasWarnings),
                    SlowCalls = executions.Count(e => e.ExecutionTimeSeconds > 1.0),
                    ThreadIds = executions.Select(e => e.ThreadId).Distinct().ToList(),
                    SourceFiles = executions.Select(e => e.SourceFile).Distinct().ToList()
                };
                
                apiStats.SuccessRate = apiStats.TotalCalls > 0 ? 
                    ((apiStats.TotalCalls - apiStats.ErrorCount) / (double)apiStats.TotalCalls) * 100 : 0;
                
                stats[apiName] = apiStats;
            }
            
            return Task.FromResult(stats);
        }

        public Task<List<string>> GetAvailableApisAsync()
        {
            return Task.FromResult(_executions.Keys.ToList());
        }

        public Task<List<string>> GetSourceFilesAsync()
        {
            var files = _executions.Values
                .SelectMany(x => x)
                .Select(x => x.SourceFile)
                .Distinct()
                .ToList();
            return Task.FromResult(files);
        }

        private async Task WriteApiLogsToFile(List<ApiExecution> executions, string outputDir, string sourceFileName)
        {
            var grouped = executions.GroupBy(e => e.ApiName);
            
            foreach (var group in grouped)
            {
                var fileName = $"{group.Key}_{Path.GetFileNameWithoutExtension(sourceFileName)}.txt";
                var filePath = Path.Combine(outputDir, fileName);
                
                await using var writer = new StreamWriter(filePath, true);
                await writer.WriteLineAsync($"Source: {sourceFileName}");
                await writer.WriteLineAsync($"API: {group.Key}");
                await writer.WriteLineAsync($"Total Executions: {group.Count()}");
                await writer.WriteLineAsync(new string('=', 80));
                
                foreach (var execution in group)
                {
                    await writer.WriteLineAsync($"\nExecution ID: {execution.Id}");
                    await writer.WriteLineAsync($"Thread: {execution.ThreadId}");
                    await writer.WriteLineAsync($"Start: {execution.StartTime}");
                    await writer.WriteLineAsync($"End: {execution.EndTime}");
                    await writer.WriteLineAsync($"Duration: {execution.ExecutionTimeSeconds:F3} seconds");
                    await writer.WriteLineAsync($"Status: {(execution.HasErrors ? "ERROR" : execution.HasWarnings ? "WARNING" : "OK")}");
                    await writer.WriteLineAsync(new string('-', 80));
                    
                    foreach (var line in execution.LogLines)
                    {
                        await writer.WriteLineAsync(line);
                    }
                    
                    if (execution.HasErrors)
                    {
                        await writer.WriteLineAsync("\nERRORS:");
                        foreach (var error in execution.ErrorLines)
                        {
                            await writer.WriteLineAsync($"  - {error}");
                        }
                    }
                    
                    if (execution.HasWarnings)
                    {
                        await writer.WriteLineAsync("\nWARNINGS:");
                        foreach (var warning in execution.WarningLines)
                        {
                            await writer.WriteLineAsync($"  - {warning}");
                        }
                    }
                    
                    if (execution.DatabaseLines.Any())
                    {
                        await writer.WriteLineAsync("\nDATABASE OPERATIONS:");
                        foreach (var dbOp in execution.DatabaseLines)
                        {
                            await writer.WriteLineAsync($"  - {dbOp}");
                        }
                    }
                }
            }
        }

        private string FindThreadHex(string pid, IEnumerable<string> threadIds)
        {
            foreach (var threadId in threadIds)
            {
                if (threadId.StartsWith(pid + "_"))
                    return threadId.Split('_')[1].Substring(2);
            }
            return "unknown";
        }
    }
}