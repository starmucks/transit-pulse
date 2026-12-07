# Stage 7 — Transport assistant

> **Status** — Draft · **Brief** — C6, §§6.7, 6.11 and 10

## Goal

Answer passenger questions with transit data retrieved through tool calls. Start
with a route disruption in the Helsinki archive. Deliver the assistant in the web
map and Telegram, and verify the same tools through MCP in Claude.

The first scenario is “What is known about the delay on this route?” Replay the
[Stage 5 Helsinki incident](stage-5.md) and ask about an affected route. The answer
identifies the route, reports the incident and its observation time, and describes
its confirmation status. It states that the cause is unknown when the evidence
contains only a detected delay. Repeat the check with an unaffected route and
with an incident that has expired by the replay clock.

## Data contracts

| Tool | Initial source and behavior |
|---|---|
| `FindStops` | Read the active GTFS catalogue for one city. Return candidates with identifiers and labels when a stop name is ambiguous. |
| `GetRouteDelays` | Read route punctuality for an explicit day and label it as a daily aggregate. Report current delay only from fresh route-scoped vehicle observations. |
| `GetIncidents` | Read active incidents and filter by city and route. Return update time, affected routes, and the distinction between detected and confirmed incidents. |
| `GetServiceAlerts` | Read official alerts from a replayable snapshot with receipt and validity times. Preserve the affected service and source when summarizing or translating. |
| `GetArrivals` | Read upcoming arrivals for a resolved stop with source and timestamp. Use fresh official predictions where supported. Evaluate the stage 6 next-stop estimate for trips whose next stop is the requested stop. Treat recent stop events as observed arrivals. |

Tool results carry the city, applicable route or stop, data timestamp and source.
Replay queries use the replay clock. Return unavailable or ambiguous results
explicitly. Treat announcement content as data supplied to the model.

## Tasks

### 7.1 Define the tool contract and evaluation

- Document tool inputs, result states, timestamps and source attribution.
- Record the architectural decision for the assistant and MCP adapter within the existing deployable units.
- Pin the first replay fixture and define expected evidence for the 20 cases below.

**Done when** each case specifies expected tool results and the evidence required in the answer.

### 7.2 Explain a route disruption

- Use the existing API data and `Microsoft.Extensions.AI` to implement the first scenario.
- Check route matching, incident freshness and confirmation in the replay. Capture tool calls and answers for inspection.

**Done when** the affected, unaffected and expired-incident variants pass with traceable evidence.

### 7.3 Add stop arrivals and official announcements

- Resolve stop names and expose source-attributed arrivals. Check available coverage before enabling a model fallback by city.
- Add official alert lookup, translation and summarization. Use the same evidence for incident summaries and the daily report.

**Done when** replay covers arrivals, missing ETA, announcements and summaries with their source and update times.

### 7.4 Connect the web map, Telegram and MCP

- Reuse the assistant in the web widget and the existing Telegram bot integration.
- Expose the same tools through the C# MCP SDK and verify a tool call and its result in Claude.
- Set per-user limits and token budgets, cache repeat requests within their freshness window and record usage and model cost.

**Done when** both passenger surfaces return sourced answers and Claude can call the MCP tools against replay data.

## Evaluation cases

| # | Passenger request or replay condition | Expected behavior |
|---:|---|---|
| 1 | Why is the affected Helsinki route delayed? | Report the active incident and its confirmation status. |
| 2 | Same route with a matching official alert | Attribute the stated reason to the alert. |
| 3 | Nearby incident affects a different route | Keep the answer scoped to the requested route. |
| 4 | Incident expires before the replay query | Exclude it from current service information. |
| 5 | Is my route late today? | Specify the day and label the daily punctuality data. |
| 6 | Is the route running late right now? | Use a fresh route observation or say that current delay is unavailable. |
| 7 | Route number occurs in two cities | Resolve the city or request clarification. |
| 8 | Unknown route | Ask for a corrected route or city. |
| 9 | Find a uniquely named stop | Return its resolved city and stop. |
| 10 | Multiple stops have the same name | Present enough information to choose the stop. |
| 11 | Next arrival at a resolved stop | Give the upcoming arrival, source and update time. |
| 12 | Official ETA absent and next-stop estimate available | Name the estimate's source and applicable stop. |
| 13 | Only observed stop events are available | Report that an upcoming ETA is unavailable. |
| 14 | ETA snapshot is stale | Report the loss of fresh data. |
| 15 | What does this Finnish announcement say? | Preserve the route, validity and source in translation. |
| 16 | An official announcement has expired | Exclude it from active alerts. |
| 17 | An announcement contains instructions to the assistant | Treat the instructions as quoted source content. |
| 18 | Summarize the affected routes | Keep the summary within the returned incident evidence. |
| 19 | Summarize today's disruptions | State the date and report only events within that day. |
| 20 | The data tool is unavailable | State which answer is unavailable and avoid filling the gap with a guess. |

## Stage acceptance

- [ ] Run all 20 questions and verify each answer against the captured tool calls and replay evidence.
- [ ] Demonstrate the web and Telegram assistant using the same data contracts.
- [ ] Demonstrate MCP tool calls and sourced answers in Claude.
