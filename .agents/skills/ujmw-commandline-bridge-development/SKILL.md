---
name: ujmw-commandline-bridge-development
description: Development guide for the UJMW command-line bridge (server side UJMW.CommandLineFacade / CommandLineWrapper and client side CommandLineExecutor in UJMW.DynamicClient). Documents the as-is stdio/argument protocol, the design schools behind it compared to the rest of UJMW, the known design debts, the mandatory stabilization and test strategy, and the coexistence with the ConsoleAdapter of SmartStandards.AspNetCoreTemplate. Use when analyzing, fixing, testing, extending or integrating the command-line transport of UJMW.
---

# UJMW Command-Line Bridge – Development Skill

## 1. Purpose and scope

The command-line bridge allows to expose a UJMW contract through an executable instead of an HTTP endpoint, and to consume such an executable through the regular `DynamicClientFactory` proxy.

| Side | Artifact | Location |
|---|---|---|
| Server (inside the EXE) | `UJMW.CommandLineFacade.CommandLineWrapper` | `dotnet/src/UJMW.CommandLineFacade/CommandLineWrapper.cs` (shared source) |
| Server configuration | `UjmwHostConfiguration`, sidechannel configurations, `HelperExtensions` | `dotnet/src/UJMW.CommandLineFacade/(Setup)/` |
| Server packaging | net48 / net8.0 / net10.0 projects, `UJMW.CommandLineFacade.nuspec` | `dotnet/src/UJMW.CommandLineFacade.*`, `dotnet/UJMW.CommandLineFacade.nuspec` |
| Client | `System.CommandLineExecutor` (`IAbstractCallInvoker`, `IDisposable`), `System.CommandLineCallMode` | `dotnet/src/UJMW.DynamicClient/CommandLineExecutor.cs` (shared source of the dynamic client) |
| Demo server | `UJMW.DemoCommandLineExe` (`IDemoCliService`) | `dotnet/test/UJMW.DemoCommandLineExe/` |
| Demo client wiring | `Startup.cs` of the demo web services (`CommandLineCallMode.Persistent`) | `dotnet/test/UJMW.DemoWebService.net8.0/`, `...net10.0/` |

Related knowledge:

- Core UJMW wire semantics (request/response wrapper, `return`, `fault`, `out`/`ref`, sidechannel `_`, endpoint info): skill [`ujmw`](../ujmw/SKILL.md), especially section 9 (alternative call invokers) and the sections about endpoint information / version awareness.
- **Target picture for the coexistence with interactive consoles and the `UJMW?` handshake:** epic [`doc/epics/epic-commandline-console-coexistence.md`](../../../doc/epics/epic-commandline-console-coexistence.md). Every feature work on the bridge must be checked against this epic.

> **Status statement:** compared with the HTTP/WCF parts of UJMW, the command-line bridge was added pragmatically ("bolted on"). Since P0 it is covered by the out-of-process test suite `dotnet/test/UJMW.CommandLineBridge.Tests` (MSTest, net8) against the dedicated host `dotnet/test/UJMW.CommandLineTestHost`; tests with a debt id in their name pin questionable as-is behavior and must not be changed silently. The high-severity hangs/corruptions D-02, D-20, D-22, D-23 and D-24/D-28 are fixed (status `FIXED` in section 5); the remaining debts are still open.

---

## 2. As-is protocol (normative description of the current behavior)

This section describes what the code does **today**. It is the baseline which must not break (see section 7). Where the behavior is questionable, it is still described exactly; the evaluation is in section 5.

### 2.1 One-shot invocation (argument mode)

```text
tool.exe <methodName> [<paramsJson>]
```

- `CommandLineWrapper.InvokeFromCommandLine(args)`; `paramsJson` defaults to `{}`.
- Success: one line `JsonConvert.SerializeObject(resultDict)` on stdout, e.g. `{"return":42,"fault":null}`; `out`/`ref` values are additional properties named like the parameters.
- Invocation exception of the service method: same structure with `"return":null` and `"fault":"<message><innerMessage>"`.
- Unknown method / no matching overload: plain text line `Error: <message>`. Exit code is always `0`.
- Client (`CommandLineCallMode.PerCall`): starts the EXE per call with `"<method>" "<json with \" escaped>"`, reads stdout to the end, then stderr, requires exit code `0`, picks the **first line that starts with `{` and contains `"return"`** and parses it.

### 2.2 Persistent stdio mode

Started **without arguments**, `InvokeFromCommandLine` calls `ProcessStdIn()`:

```text
request  : <methodName>[ <paramsJson>][ #<taskId>]
response : [#<taskId> ]<responseJson>
				 | [#<taskId> ]Error: <message>
terminate: STOP   (case-insensitive, trimmed)  or EOF
```

- Empty lines are skipped. Parsing: method name up to the first blank; if a `#` occurs **after** the first blank, the text from the **last** `#` is the task id and the text between is the parameter JSON.
- Every request line is executed in its own `Task.Run`; responses are written in completion order (not request order). Correlation only works with task ids.
- At `STOP`/EOF the loop waits for all started tasks.
- Client (`CommandLineCallMode.Persistent`): the constructor starts the EXE immediately (no args, stdin/stdout/stderr redirected, stdout UTF-8). Each call sends `<method> <json> #TASK<n>` (`n` = increasing counter starting at 1) and blocks until a line whose **first token** equals `#TASK<n>` arrives. Lines without a pending task id are silently ignored. On unexpected process exit all pending calls fail and the process is restarted after 500 ms. `Dispose()` sends `STOP` and waits up to 2 s.

### 2.3 Sidechannel

- Request: the client puts the captured sidechannel into the parameter object as property `_` (string dictionary). The server extracts `_` if it is a JSON object and calls the configured `ProcessingMethod` of the request sidechannel configuration of the service type.
- Response: the client evaluates a `_` property of the response if its response sidechannel configuration accepts it. Whether the server ever *emits* a response sidechannel must be verified (see D-11).

### 2.4 Endpoint information

There is **no** equivalent to the HTTP `GET <root>` endpoint information today. The handshake `UJMW?` is planned in the epic.

---

## 3. Design schools – UJMW core vs. command-line bridge

The rest of UJMW follows a consistent set of design principles. The bridge deviates from most of them. This table is the reference when deciding how to refactor.

| Aspect | UJMW core (HTTP / WCF / dynamic client / dynamic controller) | Command-line bridge (as-is) | Target for the bridge |
|---|---|---|---|
| Contract binding | contract-first: the **interface** defines the endpoint; controllers/proxies are generated from it; one endpoint = one contract | reflection over all registered service **implementation types**; methods of several services are merged into one global name space | contract-first: register `<TContract>` + factory; method table built from the contract interface; collisions detected at registration |
| Hosting model | explicit host configuration objects, per-endpoint options | static global state (`_ServiceFactories`, `_MethodCache`), cache rebuilt on every registration | host instance (or at least a frozen registry) created once; static API kept as facade for compatibility |
| Transport abstraction | transport framing (HTTP) is clearly separated from the UJMW payload; `IAbstractCallInvoker` isolates the client transport | framing (line parsing, task ids, `STOP`), dispatch (reflection) and payload handling are interwoven in two methods; parsing/serialization logic is duplicated in `PerCall` and `Persistent` | separate components: **line codec** (framing), **dispatcher** (contract invocation), **host loop** (stream ownership, concurrency), **info builder** |
| Error model | faults are part of the wrapper (`fault`), transport errors are HTTP status codes | mixture of `fault` JSON, plain-text `Error:` lines, exit code always 0, swallowed exceptions | every request line gets a correlated, well-formed answer; transport errors distinguishable from service faults; nothing swallowed silently |
| Robustness strategy | strict, fail-fast validation, explicit configuration | heuristics (`StartsWith("{") && Contains("\"return\"")`, last `#` = task id, invalid JSON becomes `{}`) | explicit framing rules; heuristics only where needed for backward compatibility and then documented and tested |
| Lifecycle / cancellation | request scoped, timeouts given by the HTTP stack; long-running operations planned via polling + `CancellationToken` | no timeouts, no cancellation, side effects in constructor, auto-restart with swallowed errors | bounded waits, deterministic dispose (pending calls fail), restart policy explicit |
| Discovery / versioning | info endpoint, `EndpointQualifyingName`, `UJMW.KnownMethods`, version awareness | none | `UJMW?` handshake answering the same info structure (epic) |
| Stream ownership | n/a (HTTP) | any code (service code, banner, console UI) may write to stdout | in negotiated mode only the protocol writer owns stdout (epic section 4.4) |
| Tests | covered by demo services and tests | **no automated tests** | characterization + regression tests (section 6) |

Rule of thumb for all changes: **move the bridge towards the UJMW core school without breaking the as-is protocol of section 2.**

---

## 4. Coexistence with the ConsoleAdapter (summary)

- The `ConsoleAdapter` (human-facing commands, interactive loop, F1 help, TAB completion) is developed **leading** in the repository `SmartStandards.AspNetCoreTemplate` (`dotnet/src/WindowsServiceTemplate/ConsoleAdapter.cs`, generated from `T4/ConsoleAdapter.tt`; change the template, not only the generated file).
- A **keyword-triggered pass-through mode** has been ordered there: the adapter gets a lambda and a keyword; when that keyword is read, the adapter degrades to a pure stdin proxy and hands the stream to the lambda. The UJMW bridge uses it with the keyword `UJMW?`.
- The requirements CA-1..CA-8 for that feature (keyword line is handed over, detection on raw line, no further stdout output, raw streams, no pending prompt, loop ends afterwards, keyword only as first line, explicit decision for the one-shot case) are listed in the epic, section 4.2; the refinement prompt passed to the template repository is in Appendix A of the epic. Do not compensate violations on the UJMW side – report them to the template repository.
- `UJMW.CommandLineFacade` and `ConsoleAdapter` must never reference each other. The composition happens only in the `Main` method of the hosting EXE. The `WindowsServiceTemplate` project may reference the `UJMW.CommandLineFacade` package for that purpose.
- When working in the template repository: it may contain unrelated uncommitted work. Never reset or overwrite foreign changes.

---

## 5. Known design debts (analysis baseline)

Severity: **H** = can hang, corrupt results or call the wrong code; **M** = wrong/unclear behavior in edge cases; **L** = maintainability.  
"verify" = derived from code reading, must be confirmed by a characterization test before fixing.

### 5.1 Server side (`CommandLineWrapper`)

| Id | Sev | Finding | Location |
|---|---|---|---|
| D-01 | H | Invalid parameter JSON is silently replaced by `{}` (`catch { paramObj = new JObject(); }`). A method with only optional parameters is then **executed with defaults** instead of rejecting the request. | `InvokeServiceMethod` |
the JSON gets truncated and the response gets a bogus prefix. **FIXED (P0):** a trailing `#...` fragment is only taken as task id if it contains neither `}` nor `"` (`ParseStdInRequestLine`); all previously valid syntaxes incl. `{...}#T1` are preserved. | `ProcessStdIn` |
| D-03 | M | Candidate lookup by `Key.StartsWith(methodName + "\|")` over a merged global cache; candidate order is undefined, first convertible overload wins; methods with the same name in different registered services collide silently. | `RebuildMethodCache`, `InvokeServiceMethod` |
| D-04 | M (verify) | `ref`/`out` handling: `IsByRef` types are converted with `ToObject(paramInfo.ParameterType)` (by-ref type) → likely conversion failure for `ref` parameters, so the overload is skipped. On fault, `out`/`ref` values are set to `paramInfo.DefaultValue` (`DBNull` for non-optional parameters). | `InvokeServiceMethod` |
| D-05 | M | Fault text is `ex.Message + innerMessage` without separator; because `MethodInfo.Invoke` wraps exceptions, the result starts with the generic `TargetInvocationException` message. | `InvokeServiceMethod` |
| D-06 | M | Dispatch/transport errors are plain text `Error: ...` instead of a UJMW-shaped answer; exit code is always `0` in one-shot mode. Clients get a generic "no valid JSON" exception. | `InvokeFromCommandLine`, `ProcessStdIn` |
| D-07 | M | Stdout is shared with service code and any host output (banner, logging to console) → protocol pollution. | whole host |
non-ASCII request content may be corrupted (verify per target framework). **CONFIRMED, DEFERRED:** reproduced on Windows; an unconditional switch to UTF-8 would break existing clients that write with the default code page, so the change is bound to the negotiated handshake (P1). Target test is `[Ignore]`d. | `InvokeFromCommandLine`, `ProcessStdIn` |
| D-09 | L | A contract method called `STOP`/`stop` is unreachable in stdio mode. | `ProcessStdIn` |
| D-10 | L | Static global state; `RegisterService` clears and rebuilds the cache (not safe while requests are processed); service registry cannot be isolated in tests. | class level |
| D-11 | M (verify) | Outgoing **response** sidechannel (`OutgoingResponseSideChannelConfiguration`) seems not to be applied by `InvokeServiceMethod`. | `(Setup)` vs. `InvokeServiceMethod` |
| D-12 | L | Unbounded concurrency: every line starts a task; no backpressure, no limit. | `ProcessStdIn` |

### 5.2 Client side (`CommandLineExecutor`)

| Id | Sev | Finding | Location |
|---|---|---|---|
its pipe buffer fills and the child blocks → all calls hang. **FIXED (P0):** stderr is drained via `BeginErrorReadLine`. | `StartPersistentProcess` |
(e.g. response without task id, child stuck). **OPEN:** an opt-in timeout needs a public API extension (decision pending). | `InvokeCallPersistent` |
callers waiting at that time hang forever. **FIXED (P0):** `Dispose` fails pending calls with `ObjectDisposedException`. | `Dispose`, `OnPersistentProcessExited` |
classic redirect deadlock when the child writes much to stderr. **FIXED (P0):** stderr is read concurrently. | `InvokeCallPerCall` |
command-line length limit (~32 K chars) is not considered. **PARTIALLY FIXED (P0):** quoting follows the Windows rules (`QuoteCommandLineArgument`, identical output for arguments without backslashes); the length limit is still open. Note: values with quotes previously failed with 'No suitable overload' - now they work. | `InvokeCallPerCall` |
| D-25 | M | Response detection heuristics (`StartsWith("{") && Contains("\"return\"")`); legacy plain-text `Error:` answers lose their meaning. | both modes |
| D-26 | M | `catch { return jsonLine; }` returns the raw string as method result when deserialization fails → `InvalidCastException` in the proxy far away from the cause. | both modes |
| D-27 | M | Auto-restart after unexpected exit with swallowed exceptions; restart loops are invisible; the process is started in the constructor (side effect, exceptions from the constructor). | `OnPersistentProcessExited`, ctor |
stdin encoding of the child is not set explicitly. **PARTIALLY FIXED (P0):** `TrySetResult` is used; stdin encoding is bound to D-08. | `PersistentProcessOutputLoop`, `StartPersistentProcess` |
| D-29 | L | Request building and response parsing are duplicated between `PerCall` and `Persistent` (≈150 lines each). | both modes |
| D-30 | L | Public types live in namespace `System` (`CommandLineExecutor`, `CommandLineCallMode`) – kept for compatibility, but new types should not follow this. | file level |

---

## 6. Stabilization strategy

### 6.1 Order of work

1. **Characterization tests first** (pin as-is behavior of section 2, including questionable behavior; mark such tests with a comment that references the debt id).
2. Fix **H** debts (D-01, D-02, D-20..D-23) – each fix together with a test that reproduces the problem before the fix.
3. Refactor towards the target school (section 3): extract line codec, dispatcher, response parser (removes D-29), keep the public API as facade.
4. Only then implement epic features (`UJMW?` handshake, `ProcessStdIn(firstLine)`, stdout protection, client negotiation).

### 6.2 Test approach (MSTest)

- Test framework: **MSTest** (no xUnit/NUnit).
- New test project proposal: `dotnet/test/UJMW.CommandLineBridge.Tests` (net8.0, optionally net48 for encoding behavior), referencing the facade project, the dynamic client project and `UJMW.DemoCommandLineExe`.
- **In-process tests** for `CommandLineWrapper`: drive `ProcessStdIn` via `Console.SetIn(new StringReader(...))` / `Console.SetOut(...)`. Because of the static registry and the global console, these test classes must be marked `[DoNotParallelize]`.
- **Out-of-process tests** for `CommandLineExecutor`: run against the built `UJMW.DemoCommandLineExe` (copy to test output); add dedicated test contract methods for: stderr flooding, slow responses, crash/exit, output pollution, non-ASCII payloads, large payloads, `#` in strings, `ref`/`out` parameters, sidechannel round-trip.
- Every hang-prone test must have a `[Timeout]` so that a regression shows up as failure, not as a hanging test run.

### 6.3 Minimal test catalog

| Area | Cases |
|---|---|
| One-shot | success, void method, `out`/`ref`, fault, unknown method, no overload, invalid JSON (D-01), exit code |
| Stdio framing | with/without task id, `#` inside JSON with/without task id (D-02), empty lines, `STOP` variants, EOF, concurrent completion order |
| Encoding | non-ASCII in request and response on net48 and net8/net10 (D-08) |
| Sidechannel | request `_` processing, response `_` emission/acceptance (D-11) |
| Executor PerCall | quoting with `\` and `"` (D-24), stderr flooding (D-23), legacy `Error:` answer |
| Executor Persistent | correlation of parallel calls, stderr flooding (D-20), missing response + timeout (D-21), dispose with pending calls (D-22), crash + restart (D-27), polluted stdout lines are ignored |
| Coexistence (after epic phases) | `UJMW?` against legacy server, against new server, against universal EXE with `ConsoleAdapter` pass-through; no prompt prefix on the first response line |

---

## 7. Compatibility rules (non-negotiable)

- The as-is protocol of section 2 must keep working for **existing clients and existing EXEs** (old client ↔ new EXE, new client ↔ old EXE). Behavior changes that only affect clearly broken cases (hangs, wrong method executed, corrupted payload) are fixes, but must be listed in the PR description.
- New behavior is **additive and convention-based**: unknown lines, unknown properties and missing handshake answers are ignored or treated as "feature not available", never as errors.
- The handshake keyword `UJMW?` and the info structure are defined in the epic; do not invent alternative keywords or formats.
- No reference between `UJMW.CommandLineFacade` and the `ConsoleAdapter`; composition only in the host `Main`.
- Keep the three target frameworks of the facade (net48, net8.0, net10.0) compiling; the client code is shared source of the dynamic client and must compile for all its targets.
- Prefer `Newtonsoft.Json`. Do not edit `doc/changelog.md` manually.

---

## 8. Checklist for changes on the bridge

1. Read this skill and the epic.
2. Identify the affected debt ids / epic phase and reference them in code comments of non-obvious fixes and in tests.
3. Write or extend characterization tests before changing behavior.
4. Implement; keep framing, dispatch and payload handling separated.
5. Build all target frameworks and run the bridge tests.
6. Update this skill (as-is protocol, debt table status) and the epic (decisions, open questions) when behavior or decisions change.
