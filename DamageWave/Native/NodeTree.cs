using FFXIVClientStructs.FFXIV.Component.GUI;

namespace DamageWave.Native;

/// <summary>
/// ゲームのUIの部品をつなぐ、外す。
/// 親の ChildNode がいちばん奥で、PrevSiblingNode をたどるほど手前に描かれる。
/// </summary>
internal static unsafe class NodeTree
{
    /// <summary>親の中で、いちばん手前に加える。</summary>
    public static void Append(AtkResNode* parent, AtkResNode* node)
    {
        node->ParentNode = parent;
        node->PrevSiblingNode = null;
        node->NextSiblingNode = null;

        var front = parent->ChildNode;
        if (front == null)
        {
            parent->ChildNode = node;
        }
        else
        {
            while (front->PrevSiblingNode != null) front = front->PrevSiblingNode;
            front->PrevSiblingNode = node;
            node->NextSiblingNode = front;
        }

        parent->ChildCount++;
    }

    /// <summary>親と前後の部品から切り離す。つながっていなければ何もしない。</summary>
    public static void Remove(AtkResNode* node)
    {
        var parent = node->ParentNode;
        if (parent == null) return;

        if (parent->ChildNode == node) parent->ChildNode = node->PrevSiblingNode;
        if (node->PrevSiblingNode != null) node->PrevSiblingNode->NextSiblingNode = node->NextSiblingNode;
        if (node->NextSiblingNode != null) node->NextSiblingNode->PrevSiblingNode = node->PrevSiblingNode;
        if (parent->ChildCount > 0) parent->ChildCount--;

        node->ParentNode = null;
        node->PrevSiblingNode = null;
        node->NextSiblingNode = null;
    }
}
