#pragma once

#include "CoreMinimal.h"
#include "Trace/Config.h"

// The agent exists only in builds that can trace and are not Shipping.
// Shipping strips trace and console commands, so the agent is compiled out entirely.
#define PROFILING_AGENT_ENABLED (!UE_BUILD_SHIPPING && UE_TRACE_ENABLED)

DECLARE_LOG_CATEGORY_EXTERN(LogProfilingAgent, Log, All);

namespace ProfilingAgent
{
	/** Bump when the HTTP API changes in a way the front-end must know about. */
	constexpr int32 ProtocolVersion = 1;

	/** Human-readable plugin version reported by /api/v1/status. */
	inline constexpr const TCHAR* AgentVersion = TEXT("0.1.0");

	/** Default port when -ProfilingAgentPort= is not on the command line. */
	constexpr int32 DefaultPort = 9100;
}
