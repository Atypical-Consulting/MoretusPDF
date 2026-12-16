MoretusPDF only (QuestPDF was not re-run; its figures stay in `results-2026-12-16-m1max.md`), after the allocation work of #16.
Same machine and software as the baseline run. BenchmarkDotNet leaves the Median column out of a run where it matches the Mean closely, so the report rows show means.

```

BenchmarkDotNet v0.15.8, macOS 27.0.1 (26A434) [Darwin 27.0.0]
Apple M1 Max, 1 CPU, 10 logical and 10 physical cores
.NET SDK 11.0.101
  [Host]     : .NET 10.0.10 (10.0.10, 10.0.1026.32716), Arm64 RyuJIT armv8.0-a
  DefaultJob : .NET 10.0.10 (10.0.10, 10.0.1026.32716), Arm64 RyuJIT armv8.0-a


```
| Method             | Scale | Mean       | Error     | StdDev     | Gen0       | Gen1      | Gen2      | Allocated |
|------------------- |------ |-----------:|----------:|-----------:|-----------:|----------:|----------:|----------:|
| Invoice_MoretusPDF | 1     |   4.468 ms | 0.2333 ms |  0.6731 ms |   617.1875 |  304.6875 |         - |   3.73 MB |
| Invoice_MoretusPDF | 10    |  68.643 ms | 5.0879 ms | 14.9220 ms |  5500.0000 | 2000.0000 |  750.0000 |   32.4 MB |
| Report_MoretusPDF  | 1     |  10.161 ms | 0.3238 ms |  0.9446 ms |  1078.1250 |  515.6250 |   15.6250 |    6.6 MB |
| Report_MoretusPDF  | 10    | 101.474 ms | 3.2148 ms |  8.6915 ms | 10500.0000 | 3750.0000 | 1000.0000 |  60.67 MB |

A second run of only the invoice, to check its noisy 1,000-line row:

| Method             | Scale | Mean      | Error     | StdDev    | Median    | Gen0      | Gen1      | Gen2     | Allocated |
|------------------- |------ |----------:|----------:|----------:|----------:|----------:|----------:|---------:|----------:|
| Invoice_MoretusPDF | 1     |  4.699 ms | 0.4053 ms |  1.130 ms |  4.430 ms |  593.7500 |  281.2500 |        - |   3.71 MB |
| Invoice_MoretusPDF | 10    | 64.464 ms | 6.2114 ms | 18.315 ms | 58.861 ms | 5500.0000 | 2166.6667 | 833.3333 |  32.59 MB |
