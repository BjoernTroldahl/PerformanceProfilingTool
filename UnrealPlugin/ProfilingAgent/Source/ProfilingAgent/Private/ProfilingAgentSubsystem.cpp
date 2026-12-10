#include "ProfilingAgentSubsystem.h"
#include "ProfilingAgentCommon.h"

#if PROFILING_AGENT_ENABLED
#include "Engine/GameInstance.h"
#include "Engine/World.h"
#include "Misc/CommandLine.h"
#include "Misc/Parse.h"
#include "ProfilingAgentServer.h"
#include "ProfilingAgentTrace.h"
#endif

bool UProfilingAgentSubsystem::ShouldCreateSubsystem(UObject* Outer) const
{
#if PROFILING_AGENT_ENABLED
	return Super::ShouldCreateSubsystem(Outer);
#else
	return false;
#endif
}

void UProfilingAgentSubsystem::Initialize(FSubsystemCollectionBase& Collection)
{
	Super::Initialize(Collection);

#if PROFILING_AGENT_ENABLED
	const TCHAR* CommandLine = FCommandLine::Get();

	if (FParse::Param(CommandLine, TEXT("NoProfilingAgent")))
	{
		UE_LOG(LogProfilingAgent, Display, TEXT("Profiling agent disabled by -NoProfilingAgent."));
		return;
	}

	int32 BasePort = ProfilingAgent::DefaultPort;
	FParse::Value(CommandLine, TEXT("ProfilingAgentPort="), BasePort);

	// Each PIE instance (server, client 1, client 2, ...) gets its own port: base + PIE index.
	int32 PortOffset = 0;
	if (const FWorldContext* WorldContext = GetGameInstance()->GetWorldContext())
	{
		PortOffset = FMath::Max(0, WorldContext->PIEInstance);
	}

	const int32 Port = BasePort + PortOffset;
	if (Port <= 0 || Port > 65535)
	{
		UE_LOG(LogProfilingAgent, Error, TEXT("Invalid profiling agent port %d. The agent will not start."), Port);
		return;
	}

	FString SessionId;
	FParse::Value(CommandLine, TEXT("ProfilingSessionId="), SessionId);

	Server = MakeShared<FProfilingAgentServer>(GetGameInstance(), SessionId);
	if (!Server->Start(static_cast<uint32>(Port)))
	{
		Server.Reset();
	}
#endif
}

void UProfilingAgentSubsystem::Deinitialize()
{
#if PROFILING_AGENT_ENABLED
	if (Server.IsValid())
	{
		Server->Stop();
		Server.Reset();
	}
#endif

	Super::Deinitialize();
}

void UProfilingAgentSubsystem::AddTraceBookmark(const FString& Name)
{
#if PROFILING_AGENT_ENABLED
	ProfilingAgent::Trace::AddBookmark(Name);
#endif
}

bool UProfilingAgentSubsystem::IsAgentListening() const
{
#if PROFILING_AGENT_ENABLED
	return Server.IsValid() && Server->IsListening();
#else
	return false;
#endif
}

int32 UProfilingAgentSubsystem::GetAgentPort() const
{
#if PROFILING_AGENT_ENABLED
	return Server.IsValid() ? static_cast<int32>(Server->GetPort()) : 0;
#else
	return 0;
#endif
}
