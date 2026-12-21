using Xunit;

// Plugin.Instance is a process-wide singleton shared by controller defaults.
// Run test classes sequentially so isolated plugin configuration tests never
// overlap with controller tests that fall back to the live instance.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
