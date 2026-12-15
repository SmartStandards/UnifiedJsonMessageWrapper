# Epic: Command-Line Bridge – Handshake (`UJMW?`) and Coexistence with an Interactive Console

**Status:** Concept / not yet an active requirement  
**Scope:** `UJMW.CommandLineFacade` (server side, inside the command-line EXE), `CommandLineExecutor` (client side, shared project `UJMW.DynamicClient`), and the integration with the `ConsoleAdapter` of the repository `SmartStandards.AspNetCoreTemplate` (`dotnet/src/WindowsServiceTemplate`).  
**Development skill:** [.agents/skills/ujmw-commandline-bridge-development/SKILL.md](../../.agents/skills/ujmw-commandline-bridge-development/SKILL.md) (as-is protocol, design debts, stabilization plan)

---

## 1. Motivation

The declared goal is a **universal command-line EXE** that can be used in three ways without any compromise for any of them:

| Usage | Driven by | Typical caller |
|---|---|---|
| **One-shot invocation** (`tool.exe Command args`) | `ConsoleAdapter` (human syntax) or `CommandLineWrapper` (UJMW syntax) | scripts, humans, `CommandLineExecutor` in `PerCall` mode |
| **Interactive mode** (no args, prompt, F1 help, TAB completion, history) | `ConsoleAdapter` | humans |
| **UJMW over stdio** (long-living process, line protocol on stdin/stdout) | `CommandLineWrapper` | `CommandLineExecutor` in `Persistent` mode, other UJMW stacks |

Today the last two collide: both expect to be started **without arguments** and both want to own stdin/stdout. In addition, a UJMW client currently has no way to find out *which* contract (and which version) the started EXE exposes.

This epic introduces a single in-band line `UJMW?` with a **double role**:

1. **Negotiation / information:** the EXE answers with the same endpoint-information JSON that a UJMW web service delivers on `HTTP GET <root>`. This enables contract identification and version checks.
2. **Mode switch:** the line tells the EXE "*there is no human here – from now on expect UJMW requests only*". An interactive console layer which is in charge at that moment retreats and becomes a transparent stdin/stdout pass-through into the UJMW layer.

### 1.1 Non-goals

- No change of the UJMW wire format of requests and responses (`return`, `fault`, `ref`/`out`, `_`).
- No mandatory handshake. Clients and servers which do not know the convention must keep working exactly as today (credo: **conventions only enrich behavior, they are never a precondition**; unknown, missing or ill-typed values are ignored, never treated as errors).
- No dependency between `UJMW.CommandLineFacade` and `ConsoleAdapter` in either direction. Both stay independent; they are only *composed* in the `Main` method of the hosting EXE.

---

## 2. As-is situation (summary)

Details and line-level analysis: see the development skill, sections "As-is protocol" and "Design debts".

- `CommandLineWrapper.InvokeFromCommandLine(args)`: with args → one-shot (`args[0]` = method name, `args[1]` = parameter JSON); without args → `ProcessStdIn()`.
- `ProcessStdIn()` reads lines `<method> [<paramsJson>] [#<taskId>]`, executes each line in its own task, answers `[#<taskId> ]<responseJson>` or `[#<taskId> ]Error: <message>`, terminates on a line `STOP`.
- `CommandLineExecutor` (`Persistent`) starts the EXE **without arguments**, redirects stdin/stdout/stderr, sends `<method> <json> #TASK<n>` and correlates response lines by the leading task id. Lines without a known task id are ignored.
- `ConsoleAdapter.EnterConsoleLoop()` prints a title and a hint line, and – when stdin is redirected – reads with `Console.ReadLine()` after writing the prompt (`"> "`, **without** line break) to stdout. In the template, `Program.Main` additionally prints installation hints before entering the loop.

Consequence: if a UJMW client starts a "universal EXE" without arguments today, it talks to the `ConsoleAdapter`, which neither understands the UJMW lines nor keeps stdout clean.

---

## 3. The handshake convention

### 3.1 Request

The client sends **one line**:

```text
UJMW? #INFO
```

- `UJMW?` is not a valid C# identifier. It can therefore never collide with a contract method name, nor with a `ConsoleAdapter` command (commands are method names).
- The trailing task id reuses the existing `#TASK` correlation of the line protocol. No new framing is introduced. (The concrete id value is an open question, see Q-ID.)

### 3.2 Response of a handshake-aware server

```text
#INFO {"ServiceEndpoints":[{"EndpointQualifyingName":"UJMW:<TypeAlias>/<Version>","ApiGroupName":"...","UJMW.KnownMethods":[...]}],"UJMW.Transport":"stdio", ...}
```

- The payload is the **same structure** as delivered by `DynamicControllerBase.GetRouteInfoResponse` for `HTTP GET <root>` (`ServiceEndpoints`, `EndpointQualifyingName`, `ApiGroupName`, `UJMW.KnownMethods`), serialized **without indentation** (one line).
- `EndpointQualifyingName` uses the same naming as `BuildUjmwEndpointQualifyingName` of the dynamic client, so the client can compare contract identity and version exactly as for HTTP endpoints.
- Additional properties (e.g. `UJMW.Transport`, protocol feature flags for later negotiations) are allowed and must be ignored by clients which do not know them.
- Enrichment hooks equivalent to `UjmwHostConfiguration.EndpointInfoEnricher` / `RouteInfoEnricher` of the ASP.NET Core host should be offered by the command-line host as well.

### 3.3 Response of a legacy server (already today, without any change)

The current parser of `ProcessStdIn` treats `UJMW?` as an unknown method name and answers:

```text
#INFO Error: Method 'UJMW?' not found.
```

The new client recognizes this as "**legacy server, no information available**" and continues without a version check. Because the line carries the task id, the answer is correlated cleanly and cannot be confused with other output.

### 3.4 One-shot variant (`PerCall` mode)

The client may call `tool.exe UJMW?`. A handshake-aware server prints the info JSON; a legacy server prints `Error: Method 'UJMW?' not found.` (exit code 0 today). Both are distinguishable.

### 3.5 Optional out-of-band hint: environment variable

In addition to the in-band handshake, the new `CommandLineExecutor` may set an environment variable (proposal: `UJMW_STDIO=1`) for the started process.

- It allows the EXE to select the UJMW mode **before** anything is written to stdout (no banner, no prompt, no hints).
- Legacy EXEs ignore it. EXEs started by legacy clients do not see it and fall back to in-band detection.
- It is an *enrichment* only; the in-band handshake remains the normative mechanism (works for non-.NET clients, SSH pipes, etc.).

---

## 4. Coexistence with the `ConsoleAdapter`

### 4.1 Principle: the console retreats, UJMW takes over the raw streams

The `ConsoleAdapter` is developed leading in the repository `SmartStandards.AspNetCoreTemplate`. There, a **keyword-triggered pass-through mode** has been ordered:

> The `ConsoleAdapter` can be degraded to a pure stdin proxy by a keyword. It is configured with a lambda and a keyword; when the keyword is received, the pass-through mode is activated.

This is exactly the "way out" required by this epic. Composition in the hosting EXE (conceptual, final API names are defined by the template repository):

```csharp
ConsoleAdapter consoleAdapter = new ConsoleAdapter();
// ... register console commands ...

CommandLineWrapper.RegisterService<IMyService>(() => new MyService());

// keyword 'UJMW?' => the console retreats and the UJMW layer owns stdin/stdout from now on
consoleAdapter.<RegisterPassThroughKeyword>("UJMW?", (string keywordLine) => {
	CommandLineWrapper.<ProcessStdIn>(keywordLine);
});

consoleAdapter.EnterConsoleLoop();
```

Neither component knows the other one: the `ConsoleAdapter` only knows "a keyword and a lambda", the `CommandLineWrapper` only knows "a first line that has already been read by someone else".

### 4.2 Requirements towards the `ConsoleAdapter` pass-through feature

These requirements must be fulfilled by the template side so that the UJMW layer receives an **unfalsified** stream. They are communicated to the template repository; the UJMW side must not work around violations.

| Id | Requirement | Reason |
|---|---|---|
| CA-1 | The keyword line itself is handed over to the lambda (as parameter), not swallowed. | The UJMW layer must answer the handshake (`UJMW? #INFO`), including the task id contained in that line. |
| CA-2 | The keyword is detected on the **raw line** (exact match of the first token, case-sensitive, before any tokenizing/history/help handling). | The task id suffix must not prevent detection; no "Unknown command" output may be produced. |
| CA-3 | After activation the `ConsoleAdapter` writes **nothing** to stdout anymore (no prompt, no result, no colors, no help) and does not read stdin anymore. | Every byte on stdout belongs to the UJMW protocol from that point on. |
| CA-4 | The lambda gets the raw `Console.In` / `Console.Out` (no line-by-line re-forwarding with re-encoding, no buffering by the adapter). | Concurrency of the UJMW line protocol, encoding fidelity, no additional latency. |
| CA-5 | When stdin and/or stdout are redirected, the prompt must not be written without a line break (or not at all), and banner/title output should be suppressed or terminated with a line break **before** reading the first line. | A pending `"> "` would be prepended to the first UJMW response line (`> #INFO {...}`) and break line-start correlation. |
| CA-6 | When the pass-through lambda returns, the `ConsoleAdapter` loop ends (the process is expected to terminate). | The UJMW session ends with `STOP` or EOF; returning to interactive mode would make no sense without a human. |
| CA-7 | The keyword is only honored as the **first line**, before the adapter has written anything to stdout. | A human cannot switch modes accidentally, and no human-oriented output can precede the protocol. |
| CA-8 | The one-shot argument case (`tool.exe UJMW? ...`) is explicitly decided: either supported by the same keyword in `args[0]` or explicitly out of scope of the adapter (then handled in the host `Main`). | Avoids an implicit, undocumented gap (see Q-ONESHOT). |

The complete refinement prompt passed to the template repository is listed in [Appendix A](#appendix-a-refinement-of-the-consoleadapter-pass-through-order).

### 4.3 Mode selection in the hosting `Main` (target picture)

| Start situation | Behavior |
|---|---|
| started by the SCM | Windows service (unchanged) |
| service administration args | unchanged |
| env `UJMW_STDIO=1` set (new clients only) | UJMW mode immediately: args → UJMW one-shot, no args → UJMW stdio loop; `ConsoleAdapter` is not started at all |
| args present | one-shot via `ConsoleAdapter` (see Q-ONESHOT for UJMW one-shot of legacy clients) |
| no args, interactive console | `ConsoleAdapter` interactive loop (a UJMW client always redirects stdin, so there is no ambiguity) |
| no args, redirected stdin, first line `UJMW? ...` | `ConsoleAdapter` pass-through → UJMW layer answers the handshake and continues with the stdio loop |
| no args, redirected stdin, other first line | `ConsoleAdapter` processes it as scripted console input (see Q-LEGACY for legacy UJMW clients) |

### 4.4 Stdout protection in negotiated UJMW mode

Service code may write to `Console.Out` (the demo service does it). This currently interleaves with protocol lines. In the **negotiated** mode (handshake received or env hint present) the UJMW layer should:

- keep a private writer on the original stdout for protocol lines only,
- redirect `Console.Out` to `Console.Error` (or a configurable sink) for the duration of the session.

Without negotiation the behavior stays exactly as today (no breaking change).

---

## 5. Required changes on the UJMW side

### 5.1 `UJMW.CommandLineFacade`

1. Answer `UJMW?` (stdio loop and one-shot) with the endpoint-information JSON (section 3.2).
2. New entry point for a stream that has already been partially consumed: `ProcessStdIn(string alreadyReadFirstLine)` (name to be decided); the existing parameterless `ProcessStdIn()` stays unchanged.
3. Optional `TryHandleUjmwInvocation(...)` helper for hosts without `ConsoleAdapter` (env hint evaluation, analog to `WindowsServiceAdapter.TryHandleServiceCommandlineArgs`).
4. Info enrichment hooks in the command-line `UjmwHostConfiguration`.
5. Stdout protection in negotiated mode (section 4.4).

### 5.2 `CommandLineExecutor`

1. `Persistent`: send `UJMW? #INFO` as first line, wait for the correlated answer with a timeout; accept `Error: ...` (legacy) and timeouts as "no information".
2. Skip any output which is not correlated (banner noise of legacy universal EXEs is harmless because only task-id correlated lines are evaluated).
3. Expose the received information (analog to `UjmwWebCallInvoker`, which calls the info endpoint when `uniqueMethodNameOnTransportLayer == null`).
4. Optional, opt-in version check by comparing `EndpointQualifyingName`.
5. Optionally set the env hint (section 3.5).

### 5.3 Prerequisite: stabilization

The command-line bridge has significantly more design debts than the HTTP/WCF parts of UJMW (see the development skill). **Before** the features of this epic are implemented, the existing behavior must be pinned by characterization tests (MSTest) and the critical debts must be fixed. Otherwise the new behavior cannot be verified as "non-breaking".

---

## 6. Compatibility matrix

| Client | Server | Result |
|---|---|---|
| legacy | legacy | unchanged |
| legacy | new `CommandLineWrapper` (no `ConsoleAdapter`) | unchanged (handshake is never sent, nothing else changes) |
| legacy | new universal EXE (`ConsoleAdapter` + pass-through) | depends on Q-LEGACY: either works via signature detection or is not supported (universal EXEs are new artifacts, so this is no breaking change of existing deployments) |
| new | legacy | handshake answered with `#INFO Error: Method 'UJMW?' not found.` → no info, calls work as today |
| new | new `CommandLineWrapper` | info + version check available, stdout protection active |
| new | new universal EXE | info + version check, console retreats cleanly |

---

## 7. Phases

| Phase | Content | Repository |
|---|---|---|
| P0 | Characterization tests + stabilization of the critical design debts (see skill) | UJMW |
| P1 | Handshake answer + `ProcessStdIn(firstLine)` + info hooks + stdout protection | UJMW |
| P2 | `CommandLineExecutor` handshake, info exposure, optional version check, optional env hint | UJMW |
| P3 | `ConsoleAdapter` pass-through feature (ordered, requirements CA-1..CA-8, refinement in Appendix A) | SmartStandards.AspNetCoreTemplate |
| P4 | Composition in `WindowsServiceTemplate` (`UJMW.CommandLineFacade` package reference, `Main` wiring, demo contract) | SmartStandards.AspNetCoreTemplate |
| P5 | Documentation (feature guide `doc/features/commandline-bridge.md`, `ujmw` skill section about the stdio transport) | UJMW |

---

## 8. Open questions

| Id | Question | Proposal | State |
|---|---|---|---|
| Q-ID | Task id of the handshake line (`#INFO` vs. a regular `#TASK0`) | `#INFO` (readable, cannot collide with the client counter which starts at 1) | open |
| Q-ENV | Use the env hint `UJMW_STDIO=1` in addition to the in-band handshake? | yes, as enrichment | open |
| Q-LEGACY | Universal EXE receives `<method> {json} #TASK<n>` as first line (legacy client without handshake) – switch to UJMW mode by signature? | yes, signature `#TASK<digits>` at the end + JSON object in between | open |
| Q-ONESHOT | One-shot coexistence: `ConsoleAdapter` syntax (`Cmd v1 v2`) vs. UJMW syntax (`Method {json}`) | UJMW one-shot only via env hint (new clients) or `UJMW?` as `args[0]`; otherwise `ConsoleAdapter` | open |
| Q-STDOUT | Sink for redirected `Console.Out` in negotiated mode | `Console.Error` by default, configurable | open |
| Q-API | Final names of the new facade entry points and of the `ConsoleAdapter` pass-through API | to be aligned with the template repository | open |

---

## Appendix A: Refinement of the ConsoleAdapter pass-through order

### A.1 Original order (as given to the template repository)

> Equip the ConsoleAdapter additionally with a function that allows to degrade it to a pure stdin proxy via a keyword -> it is given a lambda + a keyword which activates the pass-through mode.

### A.2 Assessment

The core idea (keyword + lambda, no mutual knowledge between `ConsoleAdapter` and `UJMW.CommandLineFacade`, composition only in `Main`) is correct and sufficient as an architecture. As an implementation order it is too open: an implementation can fulfill it formally and still be unusable for UJMW. The gaps are:

| Gap | Risk | Requirement |
|---|---|---|
| keyword comparison on the whole line | `UJMW? #INFO` is never detected | CA-2 |
| keyword line swallowed | handshake cannot be answered with the correct task id | CA-1 |
| "proxy" implemented as line-by-line forwarding | buffering, encoding issues, latency, two readers on stdin | CA-4 |
| adapter keeps writing | protocol pollution | CA-3 |
| prompt `"> "` without line break in redirected mode | first response becomes `> #INFO {...}` and is not correlated | CA-5 |
| loop continues after lambda returns | undefined state without a human | CA-6 |
| keyword honored at any time | accidental switch by humans, preceding human output | CA-7 |
| one-shot argument case undecided | undocumented gap | CA-8 |

### A.3 Refinement prompt for the template repository

> Refinement of the ConsoleAdapter pass-through mode:
> - Signature takes a keyword and a lambda with the parameters (first line, stdin reader, stdout writer).
> - The keyword is detected on the raw text of the **first** line read, before anything has been written to stdout: the first token must match exactly (case-sensitive), before tokenizing, help, history and "Unknown command" handling.
> - The complete line is handed over to the lambda.
> - From the switch on, the adapter writes nothing to stdout anymore and does not read from stdin anymore; the lambda works directly on the raw streams (no line-by-line forwarding).
> - When the lambda returns, `EnterConsoleLoop` ends.
> - With redirected stdin, prompt, title and hints are suppressed or at least terminated with a line break; this also applies to the hint output in `Program.Main`.
> - Decide and document whether the keyword is also honored as `args[0]` in the one-shot case, or whether this stays the responsibility of the host `Main`.
> - Apply the changes in the T4 template (`T4/ConsoleAdapter.tt`), not only in the generated `ConsoleAdapter.cs`.
