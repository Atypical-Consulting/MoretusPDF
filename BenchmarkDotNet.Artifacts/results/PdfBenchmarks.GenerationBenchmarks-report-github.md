```

BenchmarkDotNet v0.15.8, macOS 27.0.1 (26A434) [Darwin 27.0.0]
Apple M1 Max, 1 CPU, 10 logical and 10 physical cores
.NET SDK 11.0.101
  [Host]     : .NET 10.0.10 (10.0.10, 10.0.1026.32716), Arm64 RyuJIT armv8.0-a
  DefaultJob : .NET 10.0.10 (10.0.10, 10.0.1026.32716), Arm64 RyuJIT armv8.0-a


```
| Method             | Scale | Mean      | Error     | StdDev    | Median    | Gen0      | Gen1      | Gen2     | Allocated |
|------------------- |------ |----------:|----------:|----------:|----------:|----------:|----------:|---------:|----------:|
| **Invoice_MoretusPDF** | **1**     |  **4.699 ms** | **0.4053 ms** |  **1.130 ms** |  **4.430 ms** |  **593.7500** |  **281.2500** |        **-** |   **3.71 MB** |
| **Invoice_MoretusPDF** | **10**    | **64.464 ms** | **6.2114 ms** | **18.315 ms** | **58.861 ms** | **5500.0000** | **2166.6667** | **833.3333** |  **32.59 MB** |
