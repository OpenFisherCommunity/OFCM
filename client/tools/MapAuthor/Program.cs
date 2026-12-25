using System.Text.Json;
using System.Text.Encodings.Web;
using Rf4.Ofcm.Core;

if (args.Length != 5)
{
    Console.Error.WriteLine("用法：MapAuthor 模组标识 地图短名 中文名称 原版globalgamemanagers路径 新建项目目录");
    return 2;
}
try
{
    var owner=args[0];
    var display=args[2].Trim();
    if (display.Length==0) throw new ArgumentException("地图显示名称不能为空");
    var names=MapAuthoring.CreateIdentity(owner,args[1]);
    var project=Path.GetFullPath(args[4]);
    if (Directory.Exists(project) || File.Exists(project)) throw new IOException("输出位置已存在，保留原项目及其永久键。");
    using var stream=File.OpenRead(args[3]);
    var hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)).ToLowerInvariant();
    var settings=new JsonSerializerOptions { WriteIndented=true, Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    void Save(string file,object value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        JsonSerializer.Serialize(output,value,settings);
    }
    var mod=Path.Combine(project,"mods",owner);
    string sceneName=names.SceneName, sceneAssetPath=names.ScenePath, navigationKey=names.NavigationKey;
    string source="client/native/"+sceneName;
    var contentFiles=new[]{"shared/map.json"};
    var capabilities=new[]{"content.maps"};
    var native=new { region="CN",baseline=new {globalgamemanagersSha256=hash},managedScenes=new[]{new{sceneName,sceneAssetPath,source}}};
    Save(Path.Combine(mod,"mod.json"),new {
        id=owner,name=display,version="0.1.0",apiVersion="0.8.0",gameVersion="4.0.25034",scope="player",contentFiles,
        client=new{enabled=true,capabilities,contentFiles,runtime="declarative",native},
        server=new{enabled=true,capabilities,contentFiles,runtime="none",protocol="ofcm.mod.v1",required=false}
    });
    Save(Path.Combine(mod,"shared","map.json"),new {content=new[]{new {
        id=names.ContentId,kind="map",displayName=display,mapKey=sceneName,sceneName,serverLocationKey=sceneName,
        sceneAssetPath,navigationKey,data=new{fishRoster=Array.Empty<object>()}
    }}});
    Directory.CreateDirectory(Path.Combine(mod,"client","native"));
    Save(Path.Combine(project,"设计单.json"),new{modId=owner,目标版本="4.0.25034",
        maps=new[]{new{contentId=names.ContentId,navigationKey,managedScene=true}},expected=new{map=1},
        待填写=new[]{"玩法和依赖","出生点、水域、旅行入口和场景资源","鱼种、售票与商店（如需要）","升级、卸载和恢复验收"}});
    File.WriteAllText(Path.Combine(project,"制作说明.md"),
        $"# {display} 制作起点\n\n此目录是制作模板。尚未生成可玩的场景。\n\n"+
        $"场景名称为 `{sceneName}`，Unity 场景路径为 `{sceneAssetPath}`。导出后把场景文件放在 `mods/{owner}/{source}`。\n\n"+
        "在 shared/map.json 填入出生点、水域和鱼池。补齐旅行入口及资源后，使用制作期检查和独立客户端验证。请保留永久名称，运行位置由 OFCM 分配。\n");
    Console.WriteLine(JsonSerializer.Serialize(new {owner,sceneName,sceneAssetPath,navigationKey}));
    return 0;
}
catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
