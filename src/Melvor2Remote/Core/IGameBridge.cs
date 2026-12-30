namespace Melvor2Remote.Core;

/// <summary>
/// Platform-agnostic bridge between the HTTP server and game logic.
/// Allows automated unit and Playwright WebKit tests to run without Godot.
/// </summary>
public interface IGameBridge
{
    RemoteSnapshot GetSnapshot(int gainsWindowMinutes);
    SkillsSnapshotDto GetSkillsSnapshot();
    BankSnapshotDto GetBankSnapshot();
    ShopSnapshotDto GetShopSnapshot();
    QuestsSnapshotDto GetQuestsSnapshot();
    CompletionSnapshotDto GetCompletionSnapshot();
    GearSlotDetailDto GetGearSlotDetail(string slotId);
    SkillGearDetailDto GetSkillGear(string skillId);
    ConstellationNodesDto GetConstellationNodes(string constellationId);
    CommandResult ExecuteCommand(CommandRequest request);
    (byte[] Bytes, string ContentType, string ETag)? GetIcon(string iconKey);
}
