// Models/ApiLogModels.cs
namespace ApiLogParser.Models
{
    public class ApiExecution
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string ApiName { get; set; }
        public string ThreadId { get; set; }
        public string StartTime { get; set; }
        public string EndTime { get; set; }
        public double ExecutionTimeSeconds { get; set; }
        public List<string> LogLines { get; set; } = new List<string>();
        public List<string> ErrorLines { get; set; } = new List<string>();
        public List<string> WarningLines { get; set; } = new List<string>();
        public List<string> DatabaseLines { get; set; } = new List<string>();
        public string SourceFile { get; set; }
        public bool HasErrors => ErrorLines.Any();
        public bool HasWarnings => WarningLines.Any();
        public DateTime ParsedAt { get; set; } = DateTime.Now;
    }

    public class ApiStatistics
    {
        public string ApiName { get; set; }
        public int TotalCalls { get; set; }
        public double AverageExecutionTime { get; set; }
        public double MaxExecutionTime { get; set; }
        public double MinExecutionTime { get; set; }
        public int ErrorCount { get; set; }
        public int WarningCount { get; set; }
        public int SlowCalls { get; set; } // > 1 second
        public double SuccessRate { get; set; }
        public List<string> ThreadIds { get; set; } = new List<string>();
        public List<string> SourceFiles { get; set; } = new List<string>();
    }

    public class ParseRequest
    {
        public string DirectoryPath { get; set; }
        public string OutputDirectory { get; set; } = "ParsedLogs";
        public CustomPatterns CustomPatterns { get; set; } = new CustomPatterns();
    }

    public class CustomPatterns
    {
        public string ErrorPattern { get; set; } = @"(RT_WARNING|RT_ERROR|Error|Exception|Failed|not found)";
        public string WarningPattern { get; set; } = @"(Warning|Caution|Alert|Notice)";
        public string DatabasePattern { get; set; } = @"(ODBC:|Profile.*took.*seconds|SQLExecDirect|ExecuteCommand)";
        public string PerformancePattern { get; set; } = @"(took.*seconds|\[Time\])";
    }

    public class SearchRequest
    {
        public string ApiName { get; set; }
        public string ThreadId { get; set; }
        public double? MinExecutionTime { get; set; }
        public double? MaxExecutionTime { get; set; }
        public bool? HasErrors { get; set; }
        public bool? HasWarnings { get; set; }
        public string SourceFile { get; set; }
        public string SortBy { get; set; } = "ExecutionTime";
        public bool SortDescending { get; set; } = true;
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public string CustomRegex { get; set; }
    }
}