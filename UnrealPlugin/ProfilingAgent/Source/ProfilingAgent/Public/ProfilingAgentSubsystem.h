#pragma once

#include "CoreMinimal.h"
#include "Subsystems/GameInstanceSubsystem.h"
#include "ProfilingAgentSubsystem.generated.h"

class FProfilingAgentServer;

/**
 * Starts the profiling agent's HTTP API for each game instance (PIE instance, packaged client
 * or dedicated server) so the Performance Profiling Tool can control Unreal Insights tracing.
 *
 * Command line:
 *   -ProfilingAgentPort=<port>     Base port (default 9100). PIE instance N uses port + N.
 *   -ProfilingSessionId=<id>       Free-form ID reported in /api/v1/status, for grouping traces.
 *   -NoProfilingAgent              Do not start the agent.
 *
 * Not created in Shipping builds.
 */
UCLASS()
class PROFILINGAGENT_API UProfilingAgentSubsystem : public UGameInstanceSubsystem
{
	GENERATED_BODY()

public:
	virtual bool ShouldCreateSubsystem(UObject* Outer) const override;
	virtual void Initialize(FSubsystemCollectionBase& Collection) override;
	virtual void Deinitialize() override;

	/** Adds a named bookmark to the active trace (e.g. "MatchStart"). No-op in Shipping or when not tracing. */
	UFUNCTION(BlueprintCallable, Category = "Profiling Agent")
	static void AddTraceBookmark(const FString& Name);

	/** True when the agent's HTTP API is listening. */
	UFUNCTION(BlueprintPure, Category = "Profiling Agent")
	bool IsAgentListening() const;

	/** The port the agent is listening on, or 0 if it is not running. */
	UFUNCTION(BlueprintPure, Category = "Profiling Agent")
	int32 GetAgentPort() const;

private:
	TSharedPtr<FProfilingAgentServer> Server;
};
