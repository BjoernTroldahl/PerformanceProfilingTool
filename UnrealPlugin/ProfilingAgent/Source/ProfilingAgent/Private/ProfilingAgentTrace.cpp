#include "ProfilingAgentTrace.h"
#include "ProfilingAgentCommon.h"

#if PROFILING_AGENT_ENABLED

#include "HAL/FileManager.h"
#include "HAL/IConsoleManager.h"
#include "Misc/CommandLine.h"
#include "Misc/Parse.h"
#include "Misc/Paths.h"
#include "ProfilingDebugging/MiscTrace.h"
#include "ProfilingDebugging/TraceAuxiliary.h"
#include "Trace/Trace.h"

namespace ProfilingAgent::Trace
{
	namespace
	{
		constexpr int32 MaxChannelsPerRequest = 128;
		constexpr int32 MaxChannelNameLength = 64;
		constexpr int32 MaxHostLength = 253;
		constexpr int32 MaxFileNameLength = 100;
		constexpr int32 MaxBookmarkLength = 256;
		constexpr int32 DefaultNetTraceVerbosity = 1;
		const TCHAR* const NetChannelName = TEXT("Net");
		const TCHAR* const NetTraceVerbosityCommand = TEXT("NetTrace.SetTraceVerbosity");

		/** Verbosity set at runtime by the agent; INDEX_NONE until then. Game thread only. */
		int32 RuntimeNetTraceVerbosity = INDEX_NONE;

		bool IsChannelNameChar(const TCHAR Character)
		{
			return FChar::IsAlnum(Character) || Character == TEXT('_');
		}

		bool IsValidChannelName(const FString& Name)
		{
			if (Name.IsEmpty() || Name.Len() > MaxChannelNameLength)
			{
				return false;
			}

			for (const TCHAR Character : Name)
			{
				if (!IsChannelNameChar(Character))
				{
					return false;
				}
			}
			return true;
		}

		bool CollectChannel(const UE::Trace::FChannelInfo& Info, void* User)
		{
			TArray<FChannelState>& Channels = *static_cast<TArray<FChannelState>*>(User);
			FChannelState& State = Channels.AddDefaulted_GetRef();
			State.Name = FString(Info.Name);
			State.bEnabled = Info.bIsEnabled;
			State.bReadOnly = Info.bIsReadOnly;
			return true; // keep enumerating
		}

		// Trace channel names are registered without the "Channel" suffix, but accept both forms.
		FString NormalizeChannelName(const FString& Name)
		{
			FString Result = Name.TrimStartAndEnd();
			if (Result.Len() > 7 && Result.EndsWith(TEXT("Channel"), ESearchCase::IgnoreCase))
			{
				Result.LeftChopInline(7);
			}
			return Result;
		}

		const FChannelState* FindChannel(const TArray<FChannelState>& Channels, const FString& Name)
		{
			const FString Wanted = NormalizeChannelName(Name);
			return Channels.FindByPredicate([&Wanted](const FChannelState& State)
			{
				return NormalizeChannelName(State.Name).Equals(Wanted, ESearchCase::IgnoreCase);
			});
		}

		const TCHAR* ChannelsOrNull(const FString& Channels)
		{
			return Channels.IsEmpty() ? nullptr : *Channels;
		}

		bool EnsureNotTracing(FString& OutError)
		{
			if (FTraceAuxiliary::IsConnected())
			{
				OutError = FString::Printf(
					TEXT("A trace is already active (destination: %s). Stop it before starting a new one."),
					*FTraceAuxiliary::GetTraceDestinationString());
				return false;
			}
			return true;
		}
	}

	bool IsValidChannelList(const FString& Channels)
	{
		if (Channels.IsEmpty())
		{
			return true;
		}

		TArray<FString> Names;
		Channels.ParseIntoArray(Names, TEXT(","), /*InCullEmpty*/ false);
		if (Names.Num() > MaxChannelsPerRequest)
		{
			return false;
		}

		for (const FString& Name : Names)
		{
			if (!IsValidChannelName(Name))
			{
				return false;
			}
		}
		return true;
	}

	bool IsValidHost(const FString& Host)
	{
		if (Host.IsEmpty() || Host.Len() > MaxHostLength)
		{
			return false;
		}

		for (const TCHAR Character : Host)
		{
			const bool bAllowed = FChar::IsAlnum(Character)
				|| Character == TEXT('.')
				|| Character == TEXT('-')
				|| Character == TEXT('_')
				|| Character == TEXT(':')
				|| Character == TEXT('[')
				|| Character == TEXT(']');
			if (!bAllowed)
			{
				return false;
			}
		}
		return true;
	}

	bool IsTracing()
	{
		return FTraceAuxiliary::IsConnected();
	}

	FString GetDestination()
	{
		return FTraceAuxiliary::IsConnected() ? FTraceAuxiliary::GetTraceDestinationString() : FString();
	}

	void GetChannels(TArray<FChannelState>& OutChannels)
	{
		OutChannels.Reset();
		UE::Trace::EnumerateChannels(&CollectChannel, &OutChannels);
		OutChannels.Sort([](const FChannelState& A, const FChannelState& B)
		{
			return A.Name < B.Name;
		});
	}

	bool StartToHost(const FString& Host, const FString& Channels, FString& OutError)
	{
		if (!IsValidHost(Host))
		{
			OutError = TEXT("Invalid trace host.");
			return false;
		}
		if (!IsValidChannelList(Channels))
		{
			OutError = TEXT("Invalid channel list. Use comma-separated names containing only letters, digits and underscores.");
			return false;
		}
		if (!EnsureNotTracing(OutError))
		{
			return false;
		}

		if (!FTraceAuxiliary::Start(FTraceAuxiliary::EConnectionType::Network, *Host, ChannelsOrNull(Channels)))
		{
			OutError = FString::Printf(
				TEXT("Could not connect to a trace server at '%s'. Check that UnrealTraceServer (Unreal Insights) is running there and that TCP port 1981 is reachable."),
				*Host);
			return false;
		}

		UE_LOG(LogProfilingAgent, Display, TEXT("Trace started to host '%s' with channels '%s'."), *Host, *Channels);
		EnsureNetTraceVerbosityForNetChannel();
		return true;
	}

	bool StartToFile(const FString& FileName, const FString& Channels, FString& OutFilePath, FString& OutError)
	{
		if (!IsValidChannelList(Channels))
		{
			OutError = TEXT("Invalid channel list. Use comma-separated names containing only letters, digits and underscores.");
			return false;
		}
		if (!EnsureNotTracing(OutError))
		{
			return false;
		}

		// Only a bare file name is accepted from the network. The directory is fixed by the agent.
		FString SafeName = FPaths::MakeValidFileName(FPaths::GetBaseFilename(FileName.TrimStartAndEnd()), TEXT('_'));
		if (SafeName.IsEmpty())
		{
			SafeName = FString::Printf(TEXT("Trace_%s"), *FDateTime::Now().ToString(TEXT("%Y%m%d_%H%M%S")));
		}
		SafeName.LeftInline(MaxFileNameLength);

		const FString Directory = FPaths::ConvertRelativePathToFull(FPaths::ProfilingDir() / TEXT("Traces"));
		if (!IFileManager::Get().MakeDirectory(*Directory, /*Tree*/ true))
		{
			OutError = FString::Printf(TEXT("Could not create trace directory '%s'."), *Directory);
			return false;
		}

		OutFilePath = Directory / (SafeName + TEXT(".utrace"));
		if (!FTraceAuxiliary::Start(FTraceAuxiliary::EConnectionType::File, *OutFilePath, ChannelsOrNull(Channels)))
		{
			OutError = FString::Printf(TEXT("Could not start a file trace at '%s'."), *OutFilePath);
			return false;
		}

		UE_LOG(LogProfilingAgent, Display, TEXT("Trace started to file '%s' with channels '%s'."), *OutFilePath, *Channels);
		EnsureNetTraceVerbosityForNetChannel();
		return true;
	}

	bool Stop(FString& OutError)
	{
		if (!FTraceAuxiliary::IsConnected())
		{
			OutError = TEXT("No trace is active.");
			return false;
		}

		if (!FTraceAuxiliary::Stop())
		{
			OutError = TEXT("The engine refused to stop the trace.");
			return false;
		}

		UE_LOG(LogProfilingAgent, Display, TEXT("Trace stopped."));
		return true;
	}

	bool SetChannels(const TArray<FString>& Enable, const TArray<FString>& Disable, FString& OutError)
	{
		if (Enable.Num() + Disable.Num() > MaxChannelsPerRequest)
		{
			OutError = TEXT("Too many channels in one request.");
			return false;
		}

		TArray<FChannelState> Channels;
		GetChannels(Channels);

		// Validate everything first so a request is applied completely or not at all.
		TArray<FString> Problems;
		auto Validate = [&Channels, &Problems](const FString& Name)
		{
			if (!IsValidChannelName(Name))
			{
				Problems.Add(FString::Printf(TEXT("'%s' is not a valid channel name"), *Name));
				return;
			}
			const FChannelState* State = FindChannel(Channels, Name);
			if (State == nullptr)
			{
				Problems.Add(FString::Printf(TEXT("'%s' is not a channel in this process"), *Name));
			}
			else if (State->bReadOnly)
			{
				Problems.Add(FString::Printf(TEXT("'%s' is read-only and must be enabled with -trace= at launch"), *Name));
			}
		};

		for (const FString& Name : Enable)
		{
			Validate(Name);
		}
		for (const FString& Name : Disable)
		{
			Validate(Name);
		}

		if (Problems.Num() > 0)
		{
			OutError = FString::Join(Problems, TEXT("; ")) + TEXT(".");
			return false;
		}

		for (const FString& Name : Enable)
		{
			UE::Trace::ToggleChannel(*FindChannel(Channels, Name)->Name, true);
		}
		for (const FString& Name : Disable)
		{
			UE::Trace::ToggleChannel(*FindChannel(Channels, Name)->Name, false);
		}
		EnsureNetTraceVerbosityForNetChannel();
		return true;
	}

	void AddBookmark(const FString& Name)
	{
		const FString Trimmed = Name.TrimStartAndEnd().Left(MaxBookmarkLength);
		if (!Trimmed.IsEmpty())
		{
			TRACE_BOOKMARK(TEXT("%s"), *Trimmed);
		}
	}

	int32 GetNetTraceVerbosity()
	{
		if (RuntimeNetTraceVerbosity != INDEX_NONE)
		{
			return RuntimeNetTraceVerbosity;
		}

		int32 LaunchVerbosity = 0;
		FParse::Value(FCommandLine::Get(), TEXT("NetTrace="), LaunchVerbosity);
		return FMath::Max(LaunchVerbosity, 0);
	}

	void EnsureNetTraceVerbosityForNetChannel()
	{
		if (GetNetTraceVerbosity() > 0)
		{
			return;
		}

		TArray<FChannelState> Channels;
		GetChannels(Channels);
		const FChannelState* Net = FindChannel(Channels, NetChannelName);
		if (Net == nullptr || !Net->bEnabled)
		{
			return;
		}

		IConsoleObject* Object = IConsoleManager::Get().FindConsoleObject(NetTraceVerbosityCommand);
		IConsoleCommand* Command = Object ? Object->AsCommand() : nullptr;
		if (Command == nullptr)
		{
			UE_LOG(LogProfilingAgent, Warning,
				TEXT("The Net trace channel is enabled but NetTrace verbosity is 0 and '%s' is not available in this build. ")
				TEXT("Networking Insights will be empty: relaunch with -NetTrace=1."), NetTraceVerbosityCommand);
			return;
		}

		const TArray<FString> Args = { FString::FromInt(DefaultNetTraceVerbosity) };
		Command->Execute(Args, nullptr, *GLog);
		RuntimeNetTraceVerbosity = DefaultNetTraceVerbosity;
		UE_LOG(LogProfilingAgent, Display,
			TEXT("Set NetTrace verbosity to %d at runtime for the Net channel. Connections opened earlier may be missing; ")
			TEXT("launch with -NetTrace=1 for complete Networking Insights data."), DefaultNetTraceVerbosity);
	}
}

#endif // PROFILING_AGENT_ENABLED
