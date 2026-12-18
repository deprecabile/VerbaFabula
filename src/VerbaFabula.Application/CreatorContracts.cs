using VerbaFabula.Core;

namespace VerbaFabula.Application;

// A ready reply is durable but has not touched the editor. Only the current owner
// can merge it by sending Sync with the latest local text and the same request ID.
public sealed record CreatorView(Guid DraftId, string SettingId, string Title, string Description,
    long Revision, string Text, ChatLine[] Chat, bool Editing, Guid? RequestId, bool Ready,
    CreatorConflict[] Conflicts, bool CanUndo, AppMessage? Error);
public sealed record CreatorConflict(int Start, string Current, string Proposed);
public enum CreatorAction { Save, Send, Sync, Undo, Keep, Accept, Reset, Cancel }
public sealed record CreatorEdit(Guid EditorId, Guid DraftId, long Revision, string Text,
    CreatorAction Action = CreatorAction.Save, string? Message = null, int Index = -1, Guid? RequestId = null);
public sealed record CreatorResult(CreatorView? View, AppMessage? Error);
