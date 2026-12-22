using Xunit.Sdk;
using Xunit.v3;

// The headless Avalonia session is a single dispatcher and a single Application. Collections that render
// views, mutate application resources, or install the process-global Avalonia log sink must not overlap.
[assembly: Parallelization(Mode = ParallelMode.None)]
