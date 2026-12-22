using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;

public sealed class UnityCompatibilityTests
{
    [Test]
    public void LoadedAssembliesIncludeRuntimeAndEditorTests()
    {
        var assemblies = TEngine.Utility.Assembly.GetAssemblies();
        CollectionAssert.Contains(assemblies, typeof(TEngine.RootModule).Assembly);
        CollectionAssert.Contains(assemblies, typeof(UnityCompatibilityTests).Assembly);
    }

    [TestCase("AssetBundleDebuggerWindow", "FrameRecord", "ToggleRecord")]
    [TestCase("VisualViewers/DebuggerOperationListViewer", "TopTableView", "TableViewer")]
    [TestCase("VisualViewers/DebuggerOperationListViewer", "BottomTreeView", "TreeViewer")]
    public void YooAssetDebuggerInstantiatesCustomElements(string template, string name, string type)
    {
        const string folder = "Packages/com.tuyoogame.yooasset/Editor/AssetBundleDebugger/";
        var asset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>($"{folder}{template}.uxml");
        Assert.IsNotNull(asset, template);
        var element = asset.Instantiate().Q(name);
        Assert.IsNotNull(element, name);
        Assert.AreEqual($"YooAsset.Editor.{type}", element.GetType().FullName);
    }
}
