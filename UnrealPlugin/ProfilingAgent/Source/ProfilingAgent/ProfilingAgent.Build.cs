using UnrealBuildTool;

public class ProfilingAgent : ModuleRules
{
	public ProfilingAgent(ReadOnlyTargetRules Target) : base(Target)
	{
		PCHUsage = PCHUsageMode.UseExplicitOrSharedPCHs;

		PublicDependencyModuleNames.AddRange(new string[]
		{
			"Core",
			"CoreUObject",
			"Engine"
		});

		PrivateDependencyModuleNames.AddRange(new string[]
		{
			"HTTPServer",
			"Json",
			"TraceLog"
		});
	}
}
