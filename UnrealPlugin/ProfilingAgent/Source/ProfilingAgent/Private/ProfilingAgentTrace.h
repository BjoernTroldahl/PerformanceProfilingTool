#pragma once

#include "CoreMinimal.h"

/**
 * Thin, validated wrapper around Unreal's trace API (FTraceAuxiliary and UE::Trace).
 * All functions must be called on the game thread.
 */
namespace ProfilingAgent::Trace
{
	struct FChannelState
	{
		FString Name;
		bool bEnabled = false;
		/** Read-only channels cannot be toggled at runtime; they must be set on the command line at launch. */
		bool bReadOnly = false;
	};

	/** True when the list is empty or a comma-separated list of [A-Za-z0-9_] channel names. */
	bool IsValidChannelList(const FString& Channels);

	/** True for a plausible host name, IPv4 or IPv6 address (optionally with :port). */
	bool IsValidHost(const FString& Host);

	bool IsTracing();
	FString GetDestination();
	void GetChannels(TArray<FChannelState>& OutChannels);

	/** Streams the trace to an UnrealTraceServer at Host (default trace port 1981). */
	bool StartToHost(const FString& Host, const FString& Channels, FString& OutError);

	/** Writes the trace to <Project>/Saved/Profiling/Traces/<FileName>.utrace on the target machine. */
	bool StartToFile(const FString& FileName, const FString& Channels, FString& OutFilePath, FString& OutError);

	bool Stop(FString& OutError);

	/**
	 * Enables/disables runtime channels. Validates every name first and applies nothing
	 * if any channel is unknown or read-only.
	 */
	bool SetChannels(const TArray<FString>& Enable, const TArray<FString>& Disable, FString& OutError);

	void AddBookmark(const FString& Name);
}
