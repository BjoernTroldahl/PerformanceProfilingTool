#pragma once

#include "CoreMinimal.h"
#include "ProfilingAgentCommon.h"

#if PROFILING_AGENT_ENABLED

#include "HttpRouteHandle.h"
#include "HttpServerConstants.h"
#include "HttpServerResponse.h"

class IHttpRouter;
class UGameInstance;
struct FHttpServerRequest;

/**
 * Small REST API on top of Unreal's HTTPServer module.
 *
 *   GET  /api/v1/status          Process, role, map and trace state (incl. every channel).
 *   POST /api/v1/trace/start     {"destination":"host","host":"10.0.0.5","channels":"Cpu,Gpu"}
 *                                {"destination":"file","fileName":"MyTrace","channels":"Cpu"}
 *   POST /api/v1/trace/stop      {}
 *   POST /api/v1/trace/channels  {"enable":["Counters"],"disable":["Stats"]}
 *   POST /api/v1/trace/bookmark  {"name":"MatchStart"}
 *
 * Every response is JSON with "ok": true/false and, on failure, "error": "...".
 * Handlers run on the game thread.
 */
class FProfilingAgentServer : public TSharedFromThis<FProfilingAgentServer>
{
public:
	FProfilingAgentServer(UGameInstance* InGameInstance, const FString& InSessionId);
	~FProfilingAgentServer();

	FProfilingAgentServer(const FProfilingAgentServer&) = delete;
	FProfilingAgentServer& operator=(const FProfilingAgentServer&) = delete;

	/** Binds the routes on Port. Returns false if the port could not be bound. */
	bool Start(uint32 InPort);

	/** Unbinds all routes. Safe to call more than once. */
	void Stop();

	bool IsListening() const { return Router.IsValid(); }
	uint32 GetPort() const { return Port; }

private:
	using FHandlerMethod = TUniquePtr<FHttpServerResponse> (FProfilingAgentServer::*)(const FHttpServerRequest&);

	void BindRoute(const TCHAR* Path, EHttpServerRequestVerbs Verb, FHandlerMethod Method);

	static TUniquePtr<FHttpServerResponse> Dispatch(
		const TWeakPtr<FProfilingAgentServer>& WeakServer,
		FHandlerMethod Method,
		const FHttpServerRequest& Request);

	TUniquePtr<FHttpServerResponse> HandleStatus(const FHttpServerRequest& Request);
	TUniquePtr<FHttpServerResponse> HandleTraceStart(const FHttpServerRequest& Request);
	TUniquePtr<FHttpServerResponse> HandleTraceStop(const FHttpServerRequest& Request);
	TUniquePtr<FHttpServerResponse> HandleTraceChannels(const FHttpServerRequest& Request);
	TUniquePtr<FHttpServerResponse> HandleTraceBookmark(const FHttpServerRequest& Request);

	TWeakObjectPtr<UGameInstance> GameInstance;
	FString SessionId;
	TSharedPtr<IHttpRouter> Router;
	TArray<FHttpRouteHandle> RouteHandles;
	uint32 Port = 0;
};

#endif // PROFILING_AGENT_ENABLED
