using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using APCS.Application.Abstractions.Ai;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.Features.Assistant.Common;
using APCS.Application.Features.Assistant.Guardrails;
using APCS.Application.Features.Assistant.Tools;
using APCS.Application.Features.Assistant.Tools.ClientActions;
using APCS.Application.Features.Rag.Dtos;
using APCS.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace APCS.Application.Features.Assistant;

public sealed partial class AssistantAgentLoop(
    IAssistantChatModel chatModel,
    AssistantPromptBuilder promptBuilder,
    AssistantToolRegistry registry,
    AssistantInputGuard inputGuard,
    IAssistantTopicRouter topicRouter,
    AssistantKnowledgeBase knowledgeBase,
    IRepository<AssistantConversation> conversations,
    IRepository<AssistantMessage> messages,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<AssistantAgentLoop> logger)
{
    private const string KnowledgeToolName = "search_faq";
    private const string PrefetchCallId = "prefetch";
    private const string CachedModelName = "cache";
    private const string GuardrailModelName = "guardrail";
    private const int ReplayChunkChars = 48;
    private const int MaxEmptyRetries = 1;
    private const string EmptyResponseMessage = "Podi could not come up with an answer. Please rephrase or try again.";
    private const string CompletionDoneMarker = "DONE";
    private const string CompletionCheckNote =
        "<completion_check>Read the user's latest message again. If an in-scope question is not answered yet, answer it now in plain text. "
        + "If an in-scope requested change or action has not been made yet, call the tool for it now. "
        + "Never summarise or repeat what you already did. If everything is done, reply with exactly DONE and nothing else.</completion_check>";
    private const string ArrangeNextNote =
        "<arrange_next>Offer a vertical layout for the steps proposed in this turn with arrange_workflow_canvas. Do not say the layout has been applied. Do not add, remove or reconfigure steps.</arrange_next>";
    private const string FinalAnswerNote =
        "<final_answer>You can no longer call tools in this turn. Answer the in-scope part of the request in plain text: say briefly what you found, "
        + "what blocked you, and the next step the user can take.</final_answer>";
    private static readonly HashSet<string> InternalToolErrors = ["unknown_tool", "invalid_arguments", "invalid_operations", "tool_failed", "missing_run"];

    public async IAsyncEnumerable<AssistantStreamEvent> RunAsync(
        AssistantChatSession session,
        [EnumeratorCancellation] CancellationToken cancellationToken = default,
        Func<AssistantTurnEnd>? cancelledAs = null)
    {
        var state = new AssistantTurnState();
        var outputGuard = new AssistantOutputGuard(AssistantPromptBuilder.Instructions, registry.Names);
        try
        {
            await foreach (var streamEvent in RunTurnAsync(session, state, cancellationToken))
            {
                var safeText = streamEvent.Data is AssistantDeltaEventData delta ? outputGuard.Push(delta.Text) : outputGuard.Flush();
                if (outputGuard.LeakDetected)
                    break;
                if (safeText.Length > 0)
                    yield return AssistantStreamEvent.Delta(safeText);
                if (streamEvent.Data is not AssistantDeltaEventData)
                    yield return streamEvent;
            }

            var tail = outputGuard.Flush();
            if (tail.Length > 0 && !outputGuard.LeakDetected)
                yield return AssistantStreamEvent.Delta(tail);
        }
        finally
        {
            ApplyOutputGuard(session, state, outputGuard);
            var end = state.Error is { } error ? AssistantTurnEnd.Failed(error)
                : state.Finished ? AssistantTurnEnd.Done
                : cancellationToken.IsCancellationRequested ? cancelledAs?.Invoke() ?? AssistantTurnEnd.Stopped
                : AssistantTurnEnd.Failed();
            await SaveAssistantMessageAsync(session, state, end);
        }

        if (state.Error is { } failure)
        {
            yield return AssistantStreamEvent.Error(failure.Code, failure.Message);
            yield break;
        }

        if (state.FromCache)
        {
            yield return AssistantStreamEvent.Done(session.AssistantMessageId, CachedModelName, state.InputTokens ?? 0, state.OutputTokens ?? 0);
            yield break;
        }

        if (state.CanCacheAnswer && state.UsedOnlyKnowledgeTools && state.LastToolFailure is null && !state.Guarded)
            await knowledgeBase.SaveAnswerAsync(session, new AssistantCachedAnswer(state.Text, state.Citations), CancellationToken.None);

        yield return AssistantStreamEvent.Done(session.AssistantMessageId, state.Model ?? chatModel.ModelName, state.InputTokens, state.OutputTokens);
    }

    private async IAsyncEnumerable<AssistantStreamEvent> RunTurnAsync(
        AssistantChatSession session,
        AssistantTurnState state,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var verdict = inputGuard.Check(session.Message);
        if (verdict.Kind == AssistantInputVerdictKind.Block)
        {
            AssistantGuardrailLog.Triggered(logger, AssistantGuardrailKinds.InputBlock, verdict.Rule!, session, session.Message);
            var refusal = AssistantInputGuard.RefusalFor(session.Message);
            state.AppendText(refusal);
            state.Guard(GuardrailModelName);
            state.Finished = true;
            yield return AssistantStreamEvent.Delta(refusal);
            yield break;
        }

        var flagged = verdict.Kind == AssistantInputVerdictKind.Flag;
        if (flagged)
            AssistantGuardrailLog.Triggered(logger, AssistantGuardrailKinds.InputFlag, verdict.Rule!, session, session.Message);

        var originalMessage = session.Message;
        var topic = await topicRouter.RouteAsync(session, cancellationToken);
        state.RecordUsage(topic.Usage);
        if (topic.Reply is { } topicReply)
        {
            state.AppendText(topicReply);
            state.Guard(GuardrailModelName);
            state.Finished = true;
            yield return AssistantStreamEvent.Delta(topicReply);
            yield break;
        }

        if (topic.AllowedMessage is not { } allowedMessage)
        {
            var (code, message) = AssistantErrors.FromModelFailure(topic.FailureCode);
            state.Error = new AssistantErrorData(code, message);
            yield break;
        }

        state.CanCacheAnswer = allowedMessage == originalMessage;
        session = session with { Message = allowedMessage };
        bool AllowsWorkflowAction(Func<string, bool> requested) =>
            !flagged && requested(originalMessage) && (state.CanCacheAnswer || requested(allowedMessage));

        var toolContext = new AssistantToolContext(session.ConversationId, session.UserId, session.Caller, session.Context)
        {
            CanAutoApplyArrangement = AllowsWorkflowAction(AssistantWorkflowRequest.RequestsArrangement)
        };
        var requestedSave = AllowsWorkflowAction(AssistantWorkflowRequest.RequestsSave);
        var requestedRun = AllowsWorkflowAction(AssistantWorkflowRequest.RequestsRun);
        var requestedNodeMove = AllowsWorkflowAction(AssistantWorkflowRequest.RequestsNodeMove);

        var cachedAnswer = state.CanCacheAnswer ? await knowledgeBase.GetAnswerAsync(session, cancellationToken) : null;
        if (cachedAnswer is not null)
        {
            foreach (var cachedEvent in ReplayCachedAnswer(cachedAnswer, state))
                yield return cachedEvent;
            state.FromCache = true;
            state.Finished = true;
            yield break;
        }

        IReadOnlyList<RagSearchResultDto> articles = [];
        if (AssistantKnowledgeBase.ShouldPrefetch(session))
        {
            yield return AssistantStreamEvent.ToolStarted(PrefetchCallId, KnowledgeToolName);
            articles = await knowledgeBase.PrefetchAsync(session, cancellationToken);
            state.ToolCalls.Add(new AssistantToolCallData(KnowledgeToolName, true));
            yield return AssistantStreamEvent.ToolFinished(PrefetchCallId, KnowledgeToolName, true);
        }

        var tools = registry.Resolve(toolContext);
        var declarations = tools.Select(tool => tool.Declaration).ToArray();
        var conversation = promptBuilder.Build(session, articles, flagged).ToList();
        var endTurn = false;
        var completionCheckUsed = false;
        var isCompletionCheck = false;
        var arrangedThisTurn = false;
        var needsArrange = false;
        var arrangeNoteUsed = false;
        var emptyRetriesLeft = MaxEmptyRetries;

        for (var iteration = 1; iteration <= AssistantLimits.MaxToolIterations + 1; iteration++)
        {
            AssistantModelUpdate? completed = null;
            var textBefore = state.Text.Length;
            var heldText = new StringBuilder();
            var completionPass = isCompletionCheck;
            var checkFailed = false;
            isCompletionCheck = false;
            await foreach (var update in chatModel.StreamAsync(new(conversation, declarations, !endTurn), cancellationToken))
            {
                if (update.Kind == AssistantModelUpdateKind.Text && update.Text is { } text)
                {
                    if (completionPass)
                    {
                        heldText.Append(text);
                        continue;
                    }

                    var delta = state.Text.Length == textBefore ? state.WithParagraphBreak(text) : text;
                    state.AppendText(delta);
                    yield return AssistantStreamEvent.Delta(delta);
                }
                else if (update.Kind == AssistantModelUpdateKind.Failed)
                {
                    if (completionPass && state.HasVisibleOutput)
                    {
                        checkFailed = true;
                        break;
                    }

                    var (code, message) = AssistantErrors.FromModelFailure(update.FailureCode);
                    if (code == AssistantErrors.BlockedCode)
                        AssistantGuardrailLog.Triggered(logger, AssistantGuardrailKinds.ModelBlocked, update.FailureCode ?? code, session);
                    state.Error = new AssistantErrorData(code, message);
                    yield break;
                }
                else if (update.Kind == AssistantModelUpdateKind.Completed)
                {
                    completed = update;
                }
                else if (update.Kind == AssistantModelUpdateKind.Retrying)
                {
                    yield return AssistantStreamEvent.Status(update.RetryInSeconds ?? 0);
                }
            }

            if (checkFailed)
                break;

            var completionText = heldText.ToString().Trim();
            if (completionPass && completionText.Length > 0 && !IsCompletionDone(completionText) && !RepeatsEarlierText(state.Text, completionText))
            {
                var delta = state.WithParagraphBreak(completionText);
                state.AppendText(delta);
                yield return AssistantStreamEvent.Delta(delta);
            }

            state.RecordUsage(completed);
            if (!completionPass && completed?.Message is not { ToolCalls.Count: > 0 } && state.Text.Length == textBefore && !state.HasVisibleOutput && emptyRetriesLeft > 0)
            {
                emptyRetriesLeft--;
                iteration--;
                continue;
            }

            if (endTurn || completed?.Message is not { ToolCalls.Count: > 0 } assistantTurn)
                break;

            conversation.Add(assistantTurn);
            var modelWroteText = state.Text.Length > textBefore;
            var roundEndsTurn = false;
            var roundAsksUser = false;
            var roundHasReply = modelWroteText;
            var roundHasFinalText = false;
            var roundDeclaresDone = false;
            var moreRequests = false;
            foreach (var call in assistantTurn.ToolCalls)
            {
                var canPropose = call.Name switch
                {
                    ArrangeWorkflowCanvasTool.ActionKind => !arrangedThisTurn && (toolContext.CanAutoApplyArrangement || needsArrange),
                    EditWorkflowCanvasTool.ActionKind => requestedNodeMove || !CanvasOperations(call.Arguments).Contains("move_node"),
                    SaveWorkflowTool.ActionKind => requestedSave,
                    RunWorkflowTool.ActionKind or "start_workflow_run" => requestedRun,
                    _ => true
                };
                if (!canPropose)
                {
                    var denied = AssistantToolOutcome.Error("action_not_requested",
                        "This action is not authorized by the latest user message. Do not suggest it or say it happened.");
                    conversation.Add(AssistantModelMessage.Tool(new AssistantToolResult(call.CallId, call.Name, denied.ModelResultJson)));
                    state.ToolCalls.Add(new AssistantToolCallData(call.Name, false));
                    continue;
                }

                yield return AssistantStreamEvent.ToolStarted(call.CallId, call.Name);
                var outcome = await ExecuteToolSafelyAsync(toolContext, tools, call, cancellationToken);
                foreach (var toolEvent in outcome.Events)
                {
                    state.Record(toolEvent);
                    yield return toolEvent;
                }

                conversation.Add(AssistantModelMessage.Tool(new AssistantToolResult(call.CallId, call.Name, outcome.ModelResultJson)));
                state.ToolCalls.Add(new AssistantToolCallData(call.Name, outcome.Succeeded));
                if (!outcome.Succeeded)
                    state.LastToolFailure = FailureReply(call.Name, outcome.ModelResultJson) ?? state.LastToolFailure;
                if (outcome.Succeeded && call.Name != KnowledgeToolName && tools.FirstOrDefault(tool => tool.Name == call.Name)?.Kind == AssistantToolKind.Query)
                    state.Remember(call.Name, outcome.ModelResultJson);
                yield return AssistantStreamEvent.ToolFinished(call.CallId, call.Name, outcome.Succeeded);
                if (!outcome.EndsTurn)
                    continue;

                roundEndsTurn = true;
                roundAsksUser |= tools.FirstOrDefault(tool => tool.Name == call.Name)?.Kind == AssistantToolKind.Interaction;
                if (call.Name == ArrangeWorkflowCanvasTool.ActionKind) arrangedThisTurn = true;
                if (call.Name == EditWorkflowCanvasTool.ActionKind && outcome.Succeeded)
                {
                    var action = outcome.Events.Select(item => item.Data).OfType<AssistantClientActionData>().FirstOrDefault();
                    var operations = CanvasOperations(action?.Payload ?? default).ToArray();
                    arrangedThisTurn |= operations.Contains("move_node");
                    needsArrange |= !flagged && operations.Count(operation => operation is "add_node" or "remove_node" or "connect" or "disconnect") >= 2;
                }
                moreRequests |= AssistantToolSchemas.RequestsMore(call.Arguments);
                roundDeclaresDone |= AssistantToolSchemas.DeclaresDone(call.Arguments);
                roundHasFinalText |= outcome.FinalText is { Length: > 0 };
                roundHasReply |= outcome.FinalText is not null;
                if (outcome.FinalText is { Length: > 0 } finalText && !modelWroteText)
                {
                    var reply = state.WithParagraphBreak(finalText);
                    state.AppendText(reply);
                    yield return AssistantStreamEvent.Delta(reply);
                }
            }

            completionCheckUsed |= moreRequests;
            if (roundEndsTurn && !moreRequests)
            {
                if (needsArrange && !arrangedThisTurn && !arrangeNoteUsed && iteration < AssistantLimits.MaxToolIterations)
                {
                    arrangeNoteUsed = true;
                    conversation.Add(AssistantModelMessage.User(ArrangeNextNote));
                }
                else if (!roundHasReply)
                {
                    endTurn = true;
                }
                else if (completionCheckUsed || roundAsksUser || iteration >= AssistantLimits.MaxToolIterations || (roundHasFinalText && roundDeclaresDone))
                {
                    break;
                }
                else
                {
                    completionCheckUsed = true;
                    isCompletionCheck = true;
                    conversation.Add(AssistantModelMessage.User(CompletionCheckNote));
                }
            }

            if (iteration >= AssistantLimits.MaxToolIterations && !endTurn)
            {
                endTurn = true;
                conversation.Add(AssistantModelMessage.User(FinalAnswerNote));
            }
        }

        if (!state.HasVisibleOutput && state.LastToolFailure is { } failureReply)
        {
            state.AppendText(failureReply);
            yield return AssistantStreamEvent.Delta(failureReply);
        }

        if (!state.HasVisibleOutput)
        {
            state.Error = new AssistantErrorData(AssistantErrors.EmptyResponseCode, EmptyResponseMessage);
            yield break;
        }

        if (state.UsedOnlyKnowledgeTools && articles.Count > 0)
        {
            var citations = articles
                .GroupBy(article => article.DocumentId)
                .Select(group => new AssistantCitationData(group.Key, group.First().Title, group.First().SourceUrl))
                .ToArray();
            var citationsEvent = AssistantStreamEvent.Citations(citations);
            state.Record(citationsEvent);
            yield return citationsEvent;
        }

        state.Finished = true;
    }

    private const double RepeatedWordShare = 0.6;

    private static bool IsCompletionDone(string text) =>
        string.Equals(text.Trim().TrimEnd('.', '!'), CompletionDoneMarker, StringComparison.OrdinalIgnoreCase);

    private static bool RepeatsEarlierText(string earlierText, string text)
    {
        var earlierWords = Words(earlierText).ToHashSet(StringComparer.Ordinal);
        var words = Words(text).ToArray();
        return words.Length > 0 && words.Count(earlierWords.Contains) >= RepeatedWordShare * words.Length;
    }

    private static IEnumerable<string> Words(string text) =>
        WordPattern().Matches(text.ToLowerInvariant()).Select(match => match.Value).Where(word => word.Length > 1);

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex WordPattern();

    private static IEnumerable<string> CanvasOperations(JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("operations", out var operations)
            || operations.ValueKind != JsonValueKind.Array)
            yield break;

        foreach (var operation in operations.EnumerateArray())
            if (operation.ValueKind == JsonValueKind.Object && operation.TryGetProperty("op", out var name) && name.ValueKind == JsonValueKind.String)
                yield return name.GetString()!.Trim().ToLowerInvariant();
    }

    private static string? FailureReply(string toolName, string resultJson)
    {
        string? code;
        string? message;
        try
        {
            using var document = JsonDocument.Parse(resultJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;
            code = root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String ? error.GetString() : null;
            message = root.TryGetProperty("message", out var text) && text.ValueKind == JsonValueKind.String ? text.GetString()?.Trim() : null;
        }
        catch (JsonException)
        {
            return null;
        }

        if (string.IsNullOrEmpty(message) || code is not null && InternalToolErrors.Contains(code))
            return null;
        var lead = toolName switch
        {
            "start_workflow_run" => "I couldn't start the run",
            "workflow_run_action" => "I couldn't do that on the run",
            _ => "I couldn't finish that"
        };
        return $"{lead}: {message}";
    }

    private static IEnumerable<AssistantStreamEvent> ReplayCachedAnswer(AssistantCachedAnswer answer, AssistantTurnState state)
    {
        yield return AssistantStreamEvent.ToolStarted(PrefetchCallId, KnowledgeToolName);
        state.ToolCalls.Add(new AssistantToolCallData(KnowledgeToolName, true));
        yield return AssistantStreamEvent.ToolFinished(PrefetchCallId, KnowledgeToolName, true);
        if (answer.Citations.Count > 0)
        {
            var citationsEvent = AssistantStreamEvent.Citations(answer.Citations);
            state.Record(citationsEvent);
            yield return citationsEvent;
        }

        for (var offset = 0; offset < answer.Text.Length; offset += ReplayChunkChars)
        {
            var chunk = answer.Text.Substring(offset, Math.Min(ReplayChunkChars, answer.Text.Length - offset));
            state.AppendText(chunk);
            yield return AssistantStreamEvent.Delta(chunk);
        }
    }

    private async Task<AssistantToolOutcome> ExecuteToolSafelyAsync(
        AssistantToolContext context,
        IReadOnlyList<IAssistantTool> tools,
        AssistantToolCall call,
        CancellationToken cancellationToken)
    {
        var tool = tools.FirstOrDefault(item => item.Name == call.Name);
        if (tool is null)
            return AssistantToolOutcome.Error("unknown_tool", "That tool does not exist.");
        try
        {
            return await tool.ExecuteAsync(context, call.Arguments, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning("Assistant tool {ToolName} failed with {ExceptionType}", call.Name, exception.GetType().Name);
            return AssistantToolOutcome.Error("tool_failed", "The tool failed. Tell the user to try again.");
        }
    }

    private async Task SaveAssistantMessageAsync(AssistantChatSession session, AssistantTurnState state, AssistantTurnEnd end)
    {
        var message = await messages.GetByIdAsync(session.AssistantMessageId, CancellationToken.None);
        if (message is null)
            return;

        message.Content = state.Text;
        message.Metadata = state.BuildMetadata(end).ToJson();
        message.Model = state.Model ?? chatModel.ModelName;
        message.InputTokens = state.InputTokens;
        message.OutputTokens = state.OutputTokens;
        await messages.UpdateAsync(message, cancellationToken: CancellationToken.None);
        var conversation = await conversations.GetByIdAsync(session.ConversationId, CancellationToken.None);
        if (conversation is not null)
        {
            conversation.UpdatedAt = timeProvider.GetUtcNow().UtcDateTime;
            await conversations.UpdateAsync(conversation, cancellationToken: CancellationToken.None);
        }

        await unitOfWork.SaveChangesAsync(CancellationToken.None);
    }

    private void ApplyOutputGuard(AssistantChatSession session, AssistantTurnState state, AssistantOutputGuard outputGuard)
    {
        if (outputGuard.LeakDetected)
        {
            AssistantGuardrailLog.Triggered(logger, AssistantGuardrailKinds.PromptLeak, "system_prompt_overlap", session);
            state.ReplaceText(string.Empty);
            state.Guard(state.Model ?? GuardrailModelName);
            state.Error = new AssistantErrorData(AssistantErrors.BlockedCode, AssistantErrors.BlockedMessage);
            return;
        }

        state.ReplaceText(outputGuard.Sanitize(state.Text));
        foreach (var rule in outputGuard.RedactedSecretRules)
            AssistantGuardrailLog.Triggered(logger, AssistantGuardrailKinds.SecretRedacted, rule, session);
        foreach (var toolName in outputGuard.MentionedToolNames(state.Text))
            AssistantGuardrailLog.Triggered(logger, AssistantGuardrailKinds.ToolNameMention, toolName, session);
    }

    private sealed class AssistantTurnState
    {
        private readonly StringBuilder text = new();
        private readonly List<AssistantCitationData> citations = [];
        private readonly List<AssistantClientActionData> clientActions = [];
        private readonly List<Guid> pendingActionIds = [];
        private readonly List<AssistantToolMemoryData> toolMemory = [];
        private AssistantChoicesData? choices;

        public List<AssistantToolCallData> ToolCalls { get; } = [];

        public AssistantErrorData? Error { get; set; }

        public string? LastToolFailure { get; set; }

        public bool Finished { get; set; }

        public bool FromCache { get; set; }

        public bool CanCacheAnswer { get; set; }

        public string? Model { get; private set; }

        public int? InputTokens { get; private set; }

        public int? OutputTokens { get; private set; }

        public string Text => text.ToString();

        public IReadOnlyList<AssistantCitationData> Citations => citations;

        public bool HasVisibleOutput => text.Length > 0 || clientActions.Count > 0 || pendingActionIds.Count > 0 || choices is not null;

        public bool UsedOnlyKnowledgeTools => ToolCalls.All(call => call.Name == KnowledgeToolName) && clientActions.Count == 0 && pendingActionIds.Count == 0 && choices is null;

        public bool Guarded { get; private set; }

        public void AppendText(string value) => text.Append(value);

        public void ReplaceText(string value) => text.Clear().Append(value);

        public void Guard(string model)
        {
            Guarded = true;
            Model = model;
        }

        public string WithParagraphBreak(string value) =>
            text.Length == 0 || text[^1] == '\n' || value.StartsWith('\n') ? value : $"\n\n{value}";

        public void Remember(string toolName, string resultJson)
        {
            var result = AssistantJson.Truncate(resultJson, AssistantLimits.ToolMemoryResultChars);
            if (toolMemory.Sum(item => item.Result.Length) + result.Length <= AssistantLimits.ToolMemoryMessageChars)
                toolMemory.Add(new AssistantToolMemoryData(toolName, result));
        }

        public void RecordUsage(AssistantModelUpdate? completed)
        {
            if (completed is null)
                return;
            Model = completed.Model ?? Model;
            InputTokens = (InputTokens ?? 0) + (completed.InputTokens ?? 0);
            OutputTokens = (OutputTokens ?? 0) + (completed.OutputTokens ?? 0);
        }

        public void Record(AssistantStreamEvent streamEvent)
        {
            switch (streamEvent.Data)
            {
                case AssistantCitationsEventData data:
                    citations.AddRange(data.Items.Where(item => citations.All(existing => existing.DocumentId != item.DocumentId)));
                    break;
                case AssistantClientActionData data:
                    clientActions.Add(data);
                    break;
                case AssistantPendingActionEventData data:
                    pendingActionIds.Add(data.Id);
                    break;
                case AssistantChoicesData data:
                    choices = data;
                    break;
            }
        }

        public AssistantMessageMetadata BuildMetadata(AssistantTurnEnd end) => new(
            citations.Count > 0 ? citations : null,
            ToolCalls.Count > 0 ? ToolCalls : null,
            clientActions.Count > 0 ? clientActions : null,
            pendingActionIds.Count > 0 ? pendingActionIds : null,
            choices,
            Error ?? end.StoredError,
            AssistantMessageKinds.Chat,
            ToolMemory: toolMemory.Count > 0 ? toolMemory : null,
            Status: end.Status);
    }
}
