namespace Tessa.Desktop.Tests;

// Test classes that drive the headless app share one collection, so xUnit never runs them
// in parallel: two of them setting up the headless platform at once fail on the render
// loop's thread check (seen on the macOS runner).
[CollectionDefinition("Headless", DisableParallelization = true)]
public sealed class HeadlessGroup;
