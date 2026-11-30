using Xunit;

// The engine-bridge tests swap the process-wide Settings.OverrideFilePath, so
// they must not run in parallel with each other or with any other test that
// reads the settings (the Rage readers load the CodeWalker settings).
[assembly: CollectionBehavior(DisableTestParallelization = true)]
