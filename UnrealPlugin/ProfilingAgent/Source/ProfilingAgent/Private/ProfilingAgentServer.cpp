#include "ProfilingAgentServer.h"

#if PROFILING_AGENT_ENABLED

#include "ProfilingAgentTrace.h"

#include "Async/Async.h"
#include "Dom/JsonObject.h"
#include "Dom/JsonValue.h"
#include "Engine/GameInstance.h"
#include "Engine/World.h"
#include "HAL/PlatformProcess.h"
#include "HttpPath.h"
#include "HttpServerModule.h"
#include "HttpServerRequest.h"
#include "IHttpRouter.h"
#include "Misc/App.h"
#include "Misc/EngineVersion.h"
#include "Serialization/JsonReader.h"
#include "Serialization/JsonSerializer.h"
#include "Serialization/JsonWriter.h"

namespace
{
	constexpr int32 MaxRequestBodyBytes = 16 * 1024;

	TUniquePtr<FHttpServerResponse> MakeJsonResponse(const TSharedRef<FJsonObject>& Object, EHttpServerResponseCodes Code)
	{
		FString Body;
		const TSharedRef<TJsonWriter<TCHAR, TCondensedJsonPrintPolicy<TCHAR>>> Writer =
			TJsonWriterFactory<TCHAR, TCondensedJsonPrintPolicy<TCHAR>>::Create(&Body);
		FJsonSerializer::Serialize(Object, Writer);

		TUniquePtr<FHttpServerResponse> Response = FHttpServerResponse::Create(Body, TEXT("application/json"));
		Response->Code = Code;
		return Response;
	}

	TUniquePtr<FHttpServerResponse> MakeOkResponse(const TSharedRef<FJsonObject>& Object = MakeShared<FJsonObject>())
	{
		Object->SetBoolField(TEXT("ok"), true);
		return MakeJsonResponse(Object, EHttpServerResponseCodes::Ok);
	}

	TUniquePtr<FHttpServerResponse> MakeErrorResponse(EHttpServerResponseCodes Code, const FString& Message)
	{
		const TSharedRef<FJsonObject> Object = MakeShared<FJsonObject>();
		Object->SetBoolField(TEXT("ok"), false);
		Object->SetStringField(TEXT("error"), Message);
		return MakeJsonResponse(Object, Code);
	}

	/** Parses the request body as a JSON object. An empty body is treated as {}. */
	bool TryParseBody(const FHttpServerRequest& Request, TSharedPtr<FJsonObject>& OutObject, FString& OutError)
	{
		if (Request.Body.Num() == 0)
		{
			OutObject = MakeShared<FJsonObject>();
			return true;
		}

		if (Request.Body.Num() > MaxRequestBodyBytes)
		{
			OutError = TEXT("Request body is too large.");
			return false;
		}

		const FUTF8ToTCHAR Converted(reinterpret_cast<const ANSICHAR*>(Request.Body.GetData()), Request.Body.Num());
		const FString Text = FString::ConstructFromPtrSize(Converted.Get(), Converted.Length());

		const TSharedRef<TJsonReader<TCHAR>> Reader = TJsonReaderFactory<TCHAR>::Create(Text);
		if (!FJsonSerializer::Deserialize(Reader, OutObject) || !OutObject.IsValid())
		{
			OutError = TEXT("Request body is not a valid JSON object.");
			return false;
		}
		return true;
	}

	bool TryGetStringArray(const TSharedPtr<FJsonObject>& Object, const TCHAR* Field, TArray<FString>& OutValues, FString& OutError)
	{
		OutValues.Reset();
		if (!Object->HasField(Field))
		{
			return true;
		}

		const TArray<TSharedPtr<FJsonValue>>* Values = nullptr;
		if (!Object->TryGetArrayField(Field, Values))
		{
			OutError = FString::Printf(TEXT("'%s' must be an array of strings."), Field);
			return false;
		}

		for (const TSharedPtr<FJsonValue>& Value : *Values)
		{
			FString String;
			if (!Value.IsValid() || !Value->TryGetString(String))
			{
				OutError = FString::Printf(TEXT("'%s' must be an array of strings."), Field);
				return false;
			}
			OutValues.Add(MoveTemp(String));
		}
		return true;
	}

	const TCHAR* NetModeToRole(const ENetMode NetMode)
	{
		switch (NetMode)
		{
		case NM_DedicatedServer: return TEXT("server");
		case NM_ListenServer:    return TEXT("listenServer");
		case NM_Client:          return TEXT("client");
		case NM_Standalone:      return TEXT("standalone");
		default:                 return TEXT("unknown");
		}
	}
}

FProfilingAgentServer::FProfilingAgentServer(UGameInstance* InGameInstance, const FString& InSessionId)
	: GameInstance(InGameInstance)
	, SessionId(InSessionId)
{
}

FProfilingAgentServer::~FProfilingAgentServer()
{
	Stop();
}

bool FProfilingAgentServer::Start(const uint32 InPort)
{
	check(IsInGameThread());
	Stop();

	FHttpServerModule& HttpServer = FHttpServerModule::Get();

	// Listeners are not started automatically in packaged builds. Starting them first means
	// GetHttpRouter binds the socket immediately, so bFailOnBindFailure reports port conflicts.
	HttpServer.StartAllListeners();

	Router = HttpServer.GetHttpRouter(InPort, /*bFailOnBindFailure*/ true);
	if (!Router.IsValid())
	{
		UE_LOG(LogProfilingAgent, Warning,
			TEXT("Could not bind the profiling agent to port %u. Is another process using it? Pass -ProfilingAgentPort=<port> to choose another."),
			InPort);
		return false;
	}

	Port = InPort;
	BindRoute(TEXT("/api/v1/status"), EHttpServerRequestVerbs::VERB_GET, &FProfilingAgentServer::HandleStatus);
	BindRoute(TEXT("/api/v1/trace/start"), EHttpServerRequestVerbs::VERB_POST, &FProfilingAgentServer::HandleTraceStart);
	BindRoute(TEXT("/api/v1/trace/stop"), EHttpServerRequestVerbs::VERB_POST, &FProfilingAgentServer::HandleTraceStop);
	BindRoute(TEXT("/api/v1/trace/channels"), EHttpServerRequestVerbs::VERB_POST, &FProfilingAgentServer::HandleTraceChannels);
	BindRoute(TEXT("/api/v1/trace/bookmark"), EHttpServerRequestVerbs::VERB_POST, &FProfilingAgentServer::HandleTraceBookmark);

	UE_LOG(LogProfilingAgent, Display, TEXT("Profiling agent listening on port %u (session '%s')."), Port, *SessionId);
	return true;
}

void FProfilingAgentServer::Stop()
{
	if (Router.IsValid() && FHttpServerModule::IsAvailable())
	{
		for (const FHttpRouteHandle& Handle : RouteHandles)
		{
			Router->UnbindRoute(Handle);
		}
		UE_LOG(LogProfilingAgent, Display, TEXT("Profiling agent on port %u stopped."), Port);
	}

	// The listener itself stays owned by the HTTPServer module, which may share it with other
	// systems (e.g. Remote Control). Re-binding the same port later reuses it.
	RouteHandles.Reset();
	Router.Reset();
	Port = 0;
}

void FProfilingAgentServer::BindRoute(const TCHAR* Path, const EHttpServerRequestVerbs Verb, const FHandlerMethod Method)
{
	const TWeakPtr<FProfilingAgentServer> ServerWeakPtr = AsShared();

	const FHttpRouteHandle Handle = Router->BindRoute(FHttpPath(Path), Verb,
		FHttpRequestHandler::CreateLambda(
			[ServerWeakPtr, Method](const FHttpServerRequest& Request, const FHttpResultCallback& OnComplete)
			{
				if (IsInGameThread())
				{
					OnComplete(Dispatch(ServerWeakPtr, Method, Request));
				}
				else
				{
					// HTTPServer ticks on the game thread, but never touch engine state off it.
					AsyncTask(ENamedThreads::GameThread, [ServerWeakPtr, Method, Request, OnComplete]()
						{
							OnComplete(Dispatch(ServerWeakPtr, Method, Request));
						});
				}
				return true;
			}));

	if (Handle.IsValid())
	{
		RouteHandles.Add(Handle);
	}
	else
	{
		UE_LOG(LogProfilingAgent, Error, TEXT("Failed to bind route '%s' on port %u."), Path, Port);
	}
}

TUniquePtr<FHttpServerResponse> FProfilingAgentServer::Dispatch(
	const TWeakPtr<FProfilingAgentServer>& WeakServer,
	const FHandlerMethod Method,
	const FHttpServerRequest& Request)
{
	const TSharedPtr<FProfilingAgentServer> Server = WeakServer.Pin();
	if (!Server.IsValid())
	{
		return MakeErrorResponse(EHttpServerResponseCodes::ServiceUnavail, TEXT("The profiling agent is shutting down."));
	}
	return (Server.Get()->*Method)(Request);
}

TUniquePtr<FHttpServerResponse> FProfilingAgentServer::HandleStatus(const FHttpServerRequest& Request)
{
	const TSharedRef<FJsonObject> Root = MakeShared<FJsonObject>();
	Root->SetNumberField(TEXT("protocolVersion"), ProfilingAgent::ProtocolVersion);
	Root->SetStringField(TEXT("agentVersion"), ProfilingAgent::AgentVersion);
	Root->SetStringField(TEXT("sessionId"), SessionId);

	const TSharedRef<FJsonObject> Process = MakeShared<FJsonObject>();
	Process->SetNumberField(TEXT("pid"), FPlatformProcess::GetCurrentProcessId());
	Process->SetStringField(TEXT("machine"), FPlatformProcess::ComputerName());
	Process->SetStringField(TEXT("project"), FApp::GetProjectName());
	Process->SetStringField(TEXT("engineVersion"), FEngineVersion::Current().ToString());
	Process->SetStringField(TEXT("buildConfiguration"), LexToString(FApp::GetBuildConfiguration()));
	Process->SetBoolField(TEXT("isEditor"), GIsEditor);
	Process->SetNumberField(TEXT("port"), Port);
	Root->SetObjectField(TEXT("process"), Process);

	const TSharedRef<FJsonObject> Game = MakeShared<FJsonObject>();
	const UGameInstance* Instance = GameInstance.Get();
	const UWorld* World = Instance ? Instance->GetWorld() : nullptr;
	const FWorldContext* WorldContext = Instance ? Instance->GetWorldContext() : nullptr;
	Game->SetStringField(TEXT("role"), World ? NetModeToRole(World->GetNetMode()) : TEXT("unknown"));
	Game->SetStringField(TEXT("map"), World ? UWorld::RemovePIEPrefix(World->GetMapName()) : FString());
	Game->SetNumberField(TEXT("pieInstance"), WorldContext ? WorldContext->PIEInstance : INDEX_NONE);
	Root->SetObjectField(TEXT("game"), Game);

	const TSharedRef<FJsonObject> Trace = MakeShared<FJsonObject>();
	Trace->SetBoolField(TEXT("active"), ProfilingAgent::Trace::IsTracing());
	Trace->SetStringField(TEXT("destination"), ProfilingAgent::Trace::GetDestination());

	TArray<ProfilingAgent::Trace::FChannelState> Channels;
	ProfilingAgent::Trace::GetChannels(Channels);

	TArray<TSharedPtr<FJsonValue>> ChannelValues;
	ChannelValues.Reserve(Channels.Num());
	for (const ProfilingAgent::Trace::FChannelState& Channel : Channels)
	{
		const TSharedRef<FJsonObject> ChannelObject = MakeShared<FJsonObject>();
		ChannelObject->SetStringField(TEXT("name"), Channel.Name);
		ChannelObject->SetBoolField(TEXT("enabled"), Channel.bEnabled);
		ChannelObject->SetBoolField(TEXT("readOnly"), Channel.bReadOnly);
		ChannelValues.Add(MakeShared<FJsonValueObject>(ChannelObject));
	}
	Trace->SetArrayField(TEXT("channels"), ChannelValues);
	Trace->SetNumberField(TEXT("netTraceVerbosity"), ProfilingAgent::Trace::GetNetTraceVerbosity());
	Root->SetObjectField(TEXT("trace"), Trace);

	return MakeOkResponse(Root);
}

TUniquePtr<FHttpServerResponse> FProfilingAgentServer::HandleTraceStart(const FHttpServerRequest& Request)
{
	TSharedPtr<FJsonObject> Body;
	FString Error;
	if (!TryParseBody(Request, Body, Error))
	{
		return MakeErrorResponse(EHttpServerResponseCodes::BadRequest, Error);
	}

	FString Destination = TEXT("host");
	Body->TryGetStringField(TEXT("destination"), Destination);

	FString Channels;
	Body->TryGetStringField(TEXT("channels"), Channels);
	Channels.RemoveSpacesInline();

	if (ProfilingAgent::Trace::IsTracing())
	{
		return MakeErrorResponse(EHttpServerResponseCodes::Conflict,
			FString::Printf(TEXT("A trace is already active (destination: %s)."), *ProfilingAgent::Trace::GetDestination()));
	}

	const TSharedRef<FJsonObject> Result = MakeShared<FJsonObject>();

	if (Destination.Equals(TEXT("host"), ESearchCase::IgnoreCase))
	{
		FString Host;
		if (!Body->TryGetStringField(TEXT("host"), Host) || Host.IsEmpty())
		{
			return MakeErrorResponse(EHttpServerResponseCodes::BadRequest, TEXT("'host' is required when destination is 'host'."));
		}
		if (!ProfilingAgent::Trace::StartToHost(Host.TrimStartAndEnd(), Channels, Error))
		{
			return MakeErrorResponse(EHttpServerResponseCodes::BadRequest, Error);
		}
	}
	else if (Destination.Equals(TEXT("file"), ESearchCase::IgnoreCase))
	{
		FString FileName;
		Body->TryGetStringField(TEXT("fileName"), FileName);

		FString FilePath;
		if (!ProfilingAgent::Trace::StartToFile(FileName, Channels, FilePath, Error))
		{
			return MakeErrorResponse(EHttpServerResponseCodes::BadRequest, Error);
		}
		Result->SetStringField(TEXT("filePath"), FilePath);
	}
	else
	{
		return MakeErrorResponse(EHttpServerResponseCodes::BadRequest, TEXT("'destination' must be 'host' or 'file'."));
	}

	Result->SetStringField(TEXT("destination"), ProfilingAgent::Trace::GetDestination());
	return MakeOkResponse(Result);
}

TUniquePtr<FHttpServerResponse> FProfilingAgentServer::HandleTraceStop(const FHttpServerRequest& Request)
{
	FString Error;
	if (!ProfilingAgent::Trace::Stop(Error))
	{
		return MakeErrorResponse(EHttpServerResponseCodes::Conflict, Error);
	}
	return MakeOkResponse();
}

TUniquePtr<FHttpServerResponse> FProfilingAgentServer::HandleTraceChannels(const FHttpServerRequest& Request)
{
	TSharedPtr<FJsonObject> Body;
	FString Error;
	if (!TryParseBody(Request, Body, Error))
	{
		return MakeErrorResponse(EHttpServerResponseCodes::BadRequest, Error);
	}

	TArray<FString> Enable;
	TArray<FString> Disable;
	if (!TryGetStringArray(Body, TEXT("enable"), Enable, Error) || !TryGetStringArray(Body, TEXT("disable"), Disable, Error))
	{
		return MakeErrorResponse(EHttpServerResponseCodes::BadRequest, Error);
	}

	if (!ProfilingAgent::Trace::SetChannels(Enable, Disable, Error))
	{
		return MakeErrorResponse(EHttpServerResponseCodes::BadRequest, Error);
	}
	return MakeOkResponse();
}

TUniquePtr<FHttpServerResponse> FProfilingAgentServer::HandleTraceBookmark(const FHttpServerRequest& Request)
{
	TSharedPtr<FJsonObject> Body;
	FString Error;
	if (!TryParseBody(Request, Body, Error))
	{
		return MakeErrorResponse(EHttpServerResponseCodes::BadRequest, Error);
	}

	FString Name;
	if (!Body->TryGetStringField(TEXT("name"), Name) || Name.TrimStartAndEnd().IsEmpty())
	{
		return MakeErrorResponse(EHttpServerResponseCodes::BadRequest, TEXT("'name' is required."));
	}

	ProfilingAgent::Trace::AddBookmark(Name);
	return MakeOkResponse();
}

#endif // PROFILING_AGENT_ENABLED
