using Foundation;
using Microsoft.Maui;

namespace HotDice.Shell;

/// <summary>
/// The UIKit scene delegate. Apps built with the iOS 27 SDK (Xcode 27) must use the scene-based
/// lifecycle or they crash at launch on iOS 27 ("UIScene life cycle is required for apps built
/// with this SDK"); the build itself fails first with MT7199 when the manifest entry is missing.
/// MAUI creates the scene-backed window in <see cref="MauiUISceneDelegate"/>; the name registered
/// here must match <c>UISceneDelegateClassName</c> in Info.plist.
/// </summary>
[Register("SceneDelegate")]
public class SceneDelegate : MauiUISceneDelegate
{
}
