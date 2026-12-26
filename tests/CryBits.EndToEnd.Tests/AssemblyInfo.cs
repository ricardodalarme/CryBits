using Xunit.Sdk;
using Xunit.v3;

// Each test has its own server, ports, temp folder and clients, and mostly waits on real ticks.
[assembly: Parallelization(Mode = ParallelMode.All)]
