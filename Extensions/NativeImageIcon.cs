using FFXIVClientStructs.FFXIV.Component.GUI;
using OmenTools.Extensions;

namespace TreeToolKit;

public static unsafe class NativeImageIcon
{
    public static uint GetIconID(AtkImageNode* image) => image is null ? 0 : image->GetIconID();
}
