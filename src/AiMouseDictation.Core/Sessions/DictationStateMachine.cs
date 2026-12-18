namespace AiMouseDictation.Core.Sessions;

public enum Outcome { Inserted, CopiedToClipboard, AwaitingChip, QueuedForRetry, Silent, HeldForSecureField, InsertedBlind }

public enum FailureKind
{
    NoAudio, NoMicrophone, Audio, Network, Auth, ModelAccess, BadRequest, RateLimited, QuotaExhausted,
    Timeout, Validation, SafetyBlocked, Storage, Offline, Unknown, LocalModel,
}

public enum DictationStateKind { Idle, Warming, Recording, Finalizing, Transcribing, Inserting, Done, Cancelled, Failed }

/// <summary>Semantic state of a dictation session (ported from Jot's DictationState).</summary>
public sealed record DictationState(DictationStateKind Kind, bool Locked = false, Outcome? Outcome = null, FailureKind? Failure = null)
{
    public static readonly DictationState Idle = new(DictationStateKind.Idle);
    public static readonly DictationState Warming = new(DictationStateKind.Warming);
    public static readonly DictationState Finalizing = new(DictationStateKind.Finalizing);
    public static readonly DictationState Transcribing = new(DictationStateKind.Transcribing);
    public static readonly DictationState Inserting = new(DictationStateKind.Inserting);
    public static readonly DictationState Cancelled = new(DictationStateKind.Cancelled);

    public static DictationState Recording(bool locked) => new(DictationStateKind.Recording, locked);
    public static DictationState DoneWith(Outcome outcome) => new(DictationStateKind.Done, Outcome: outcome);
    public static DictationState FailedWith(FailureKind failure) => new(DictationStateKind.Failed, Failure: failure);

    public bool IsTerminal => Kind is DictationStateKind.Done or DictationStateKind.Cancelled or DictationStateKind.Failed;
    public bool IsActive => Kind is DictationStateKind.Warming or DictationStateKind.Recording or DictationStateKind.Finalizing
        or DictationStateKind.Transcribing or DictationStateKind.Inserting;
    /// <summary>Finalizing, transcribing or inserting: too late to cancel silently.</summary>
    public bool IsInFlight => Kind is DictationStateKind.Finalizing or DictationStateKind.Transcribing or DictationStateKind.Inserting;
}

public enum SessionEvent
{
    HotkeyBegin, LockIn, Finalize, Cancel, AbortAccidental, EngineStarted, EngineFailed, AudioFinalized, NoAudioCaptured,
    SilenceOnly, TranscriptReady, TranscriptFailed, QueuedForRetry, Inserted, InsertionFellBackToClipboard,
    FrontmostChangedAwaitingChip, InsertionBlockedSecure, InsertedBlind,
}

/// <summary>Pure transition table. Anything not listed is ignored (returns null).</summary>
public static class DictationStateMachine
{
    public static DictationState? Reduce(DictationState state, SessionEvent ev)
    {
        switch (state.Kind)
        {
            case DictationStateKind.Idle:
                if (ev == SessionEvent.HotkeyBegin) return DictationState.Warming;
                break;
            case DictationStateKind.Warming:
                if (ev == SessionEvent.EngineStarted) return DictationState.Recording(false);
                if (ev == SessionEvent.EngineFailed) return DictationState.FailedWith(FailureKind.Audio);
                if (ev is SessionEvent.Cancel or SessionEvent.AbortAccidental) return DictationState.Cancelled;
                if (ev == SessionEvent.Finalize) return DictationState.Finalizing;
                break;
            case DictationStateKind.Recording:
                if (!state.Locked && ev == SessionEvent.LockIn) return DictationState.Recording(true);
                if (ev == SessionEvent.Finalize || ev == SessionEvent.EngineFailed) return DictationState.Finalizing;
                if (ev is SessionEvent.Cancel or SessionEvent.AbortAccidental) return DictationState.Cancelled;
                break;
            case DictationStateKind.Finalizing:
                if (ev == SessionEvent.AudioFinalized) return DictationState.Transcribing;
                if (ev == SessionEvent.NoAudioCaptured) return DictationState.FailedWith(FailureKind.NoAudio);
                if (ev == SessionEvent.SilenceOnly) return DictationState.DoneWith(Outcome.Silent);
                if (ev == SessionEvent.Cancel) return DictationState.Cancelled;
                break;
            case DictationStateKind.Transcribing:
                if (ev == SessionEvent.TranscriptReady) return DictationState.Inserting;
                if (ev == SessionEvent.SilenceOnly) return DictationState.DoneWith(Outcome.Silent);
                if (ev == SessionEvent.TranscriptFailed) return DictationState.FailedWith(FailureKind.Unknown);
                if (ev == SessionEvent.QueuedForRetry) return DictationState.DoneWith(Outcome.QueuedForRetry);
                if (ev == SessionEvent.Cancel) return DictationState.Cancelled;
                break;
            case DictationStateKind.Inserting:
                if (ev == SessionEvent.Inserted) return DictationState.DoneWith(Outcome.Inserted);
                if (ev == SessionEvent.InsertedBlind) return DictationState.DoneWith(Outcome.InsertedBlind);
                if (ev == SessionEvent.InsertionFellBackToClipboard) return DictationState.DoneWith(Outcome.CopiedToClipboard);
                if (ev == SessionEvent.FrontmostChangedAwaitingChip) return DictationState.DoneWith(Outcome.AwaitingChip);
                if (ev == SessionEvent.InsertionBlockedSecure) return DictationState.DoneWith(Outcome.HeldForSecureField);
                break;
        }
        return null;
    }
}

/// <summary>What the user asked for by key press/release/click (ported from Jot's HotkeyIntent).</summary>
public enum HotkeyIntent { Begin, LockIn, Finalize, Cancel, ShortTapHint, AbortAccidental }

/// <summary>A message shown in the pill for a while without being a session state.</summary>
public sealed record Notice(string Text, TimeSpan Duration, NoticeSound Sound = NoticeSound.None);

public enum NoticeSound { None, Success }
