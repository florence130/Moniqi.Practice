using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Lumina;
using Lumina.Data.Files;
using Lumina.Models.Models;
using Lumina.Data.Parsing;
using Lumina.Extensions;
class ExtractAssets
{
    static readonly string Game = @"D:\ffxivsd\ff14_sd\game\sqpack";
    static readonly string Root = @"E:\moniqi\Assets\LocalGameAssets";
    static readonly List<object> Provenance = new();
    static GameData data;
    static void Main(string[] args)
    {
        data = new GameData(Game, new LuminaOptions{CacheFileResources=false,PanicOnSheetChecksumMismatch=false});
        if(args.Length>0 && args[0]=="raw") { foreach(var p in args.Skip(1)) SaveRaw(p); return; }
        if(args.Length>0 && args[0]=="bundle") { Bundle(args.Skip(1)); return; }
        var paths = args.Length>0 ? args : new[]{"chara/monster/m0683/obj/body/b0001/model/m0683b0001.mdl"};
        foreach(var path in paths)
        {
            try {var bits=path.Split('@');ExportModel(bits[0],bits.Length>1?int.Parse(bits[1]):1);} catch(Exception e) { Console.WriteLine("ERROR " + path + " " + e); }
        }
        WriteProvenance("model-provenance.json");
    }
    static void SaveRaw(string p)
    {
        var f=data.GetFile(p); if(f==null){Console.WriteLine("MISSING "+p);return;}
        var dest=Path.Combine(Root,"Raw",p.Replace('/',Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(dest)); File.WriteAllBytes(dest,f.Data);
        Provenance.Add(new{path=p,bytes=f.Data.Length,sha256=Convert.ToHexString(SHA256.HashData(f.Data))});
    }
    static void WriteProvenance(string name){
        var file=Path.Combine(Root,name);var merged=new Dictionary<string,JsonElement>();
        if(File.Exists(file))foreach(var entry in JsonSerializer.Deserialize<JsonElement[]>(File.ReadAllText(file)))merged[entry.GetProperty("path").GetString()]=entry;
        foreach(var item in Provenance){var entry=JsonSerializer.SerializeToElement(item);merged[entry.GetProperty("path").GetString()]=entry;}
        File.WriteAllText(file,JsonSerializer.Serialize(merged.OrderBy(x=>x.Key).Select(x=>x.Value),new JsonSerializerOptions{WriteIndented=true}));
    }
    static void ExportModel(string p,int variant=1)
    {
        int requestedVariant=variant;ushort attributeMask=1023;
        if(p.StartsWith("chara/equipment/")){
            string set=p.Split('/')[2];var imc=data.GetFile<ImcFile>("chara/equipment/"+set+"/"+set+".imc");
            int slot=Array.IndexOf(new[]{"met","top","glv","dwn","sho"},Path.GetFileNameWithoutExtension(p).Split('_').Last());
            if(imc!=null&&slot>=0){var v=variant==0?imc.GetDefaultVariant(slot):imc.GetVariant(slot,variant-1);variant=v.MaterialId;attributeMask=v.AttributeMask;Console.WriteLine("IMC "+requestedVariant+" -> material "+variant+" mask "+attributeMask);}
        }
        SaveRaw(p);
        var file = data.GetFile<MdlPrefix>(p);
        Console.WriteLine("MDL version="+file.FileHeader.Version+" meshes="+file.ModelHeader.MeshCount+" bones="+file.ModelHeader.BoneCount);
        var name=Path.GetFileNameWithoutExtension(p);
        var folder=Path.Combine(Root,"Models",name); Directory.CreateDirectory(folder);
        var mats=new List<object>();
        foreach(var mo in file.MaterialNameOffsets)
        {
            int end=Array.IndexOf(file.Strings,(byte)0,(int)mo);
            var materialName=System.Text.Encoding.UTF8.GetString(file.Strings,(int)mo,end-(int)mo);
            var materialPath=p.Substring(0,p.LastIndexOf("/model/"))+"/material/v"+variant.ToString("D4")+"/"+materialName.TrimStart('/');
            if(!data.FileExists(materialPath))materialPath=p.Substring(0,p.LastIndexOf("/model/"))+"/material/"+materialName.TrimStart('/');
            if(!data.FileExists(materialPath))materialPath=Lumina.Models.Materials.Material.ResolveRelativeMaterialPath(materialName,materialName.Contains("b0001")?1:variant);
            Console.WriteLine("MATERIAL PATH "+materialPath+" exists="+data.FileExists(materialPath));
            var mat=new Lumina.Models.Materials.Material(materialPath,1);
            try {mat.Update(data);}catch(Exception e){Console.WriteLine("MAT " + e.Message);}
            Console.WriteLine("MATERIAL " + mat.ResolvedPath + " " + mat.ShaderPack);
            var textures=new List<object>();
            if(mat.File!=null) SaveRaw(materialPath);
            var texturePaths=System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(mat.File.Data),@"(?:chara|bg|common)/[a-zA-Z0-9_./-]+\.tex").Select(m=>m.Value).Distinct().ToArray();
            foreach(var texPath in texturePaths)
            {
                var usage=texPath.EndsWith("_n.tex")?"Normal":texPath.EndsWith("_s.tex")?"Specular":texPath.EndsWith("_m.tex")?"Mask":"Diffuse";
                Console.WriteLine("  TEXTURE " + usage + " " + texPath);
                try
                {
                    SaveRaw(texPath); var tf=data.GetFile<TexFile>(texPath); if(tf==null)continue;
                    var image=tf.ImageData; var width=(int)tf.Header.Width; var height=(int)tf.Header.Height;
                    var fn=Path.GetFileNameWithoutExtension(texPath)+".png";
                    using(var bmp=new Bitmap(width,height,PixelFormat.Format32bppArgb))
                    {
                        var bd=bmp.LockBits(new Rectangle(0,0,width,height),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
                        for(int y=0;y<height;y++)Marshal.Copy(image,y*width*4,bd.Scan0+y*bd.Stride,width*4);
                        bmp.UnlockBits(bd); bmp.Save(Path.Combine(folder,fn),ImageFormat.Png);
                    }
                    textures.Add(new{usage,path=texPath,file=fn,width,height});
                }catch(Exception e){Console.WriteLine("TEX ERROR " + e.Message);}
            }
            mats.Add(new{name=Path.GetFileNameWithoutExtension(mat.ResolvedPath??mat.MaterialPath),path=materialPath,shader=mat.ShaderPack,textures});
        }
        var meshes=new List<object>();
        var boneNames=file.BoneNameOffsets.Select(o=>{int end=Array.IndexOf(file.Strings,(byte)0,(int)o);return System.Text.Encoding.UTF8.GetString(file.Strings,(int)o,end-(int)o);}).ToArray();
        var attributeNames=file.AttributeNameOffsets.Select(o=>{int end=Array.IndexOf(file.Strings,(byte)0,(int)o);return System.Text.Encoding.UTF8.GetString(file.Strings,(int)o,end-(int)o);}).ToArray();
        uint disabledAttributes=0;
        if(p.StartsWith("chara/equipment/"))for(int ai=0;ai<attributeNames.Length;ai++){
            var match=System.Text.RegularExpressions.Regex.Match(attributeNames[ai],@"^atr_[a-z]+_([a-j])$");
            if(match.Success&&(attributeMask&(1<<(match.Groups[1].Value[0]-'a')))==0)disabledAttributes|=1u<<ai;
        }
        Console.WriteLine("ATTRIBUTES "+string.Join(",",attributeNames)+" disabled="+disabledAttributes);
        for(int mi=file.Lods[0].MeshIndex;mi<file.Lods[0].MeshIndex+file.Lods[0].MeshCount;mi++)
        {
            var mesh=file.Meshes[mi];
            var pos=new List<float>();var normals=new List<float>();var uv=new List<float>();var colors=new List<float>();var weights=new List<float>();var boneIndices=new List<int>();
            using var reader=new BinaryReader(new MemoryStream(file.Data));
            for(int vi=0;vi<mesh.VertexCount;vi++)
            {
                float[] a={0,0,0,1},n={0,1,0,0},u={0,0,0,0},c={1,1,1,1};
                byte[] wi=new byte[4],bi=new byte[4];wi[0]=255;
                foreach(var e in file.VertexDeclarations[mi].VertexElements)
                {
                    reader.BaseStream.Position=file.FileHeader.VertexOffset[0]+mesh.VertexBufferOffset[e.Stream]+vi*mesh.VertexBufferStride[e.Stream]+e.Offset;
                    if(e.Usage==1){wi=reader.ReadBytes(e.Type==17?8:4);continue;}
                    if(e.Usage==2){bi=reader.ReadBytes(e.Type==17?8:4);continue;}
                    if(e.Usage!=0&&e.Usage!=3&&e.Usage!=4&&e.Usage!=7)continue;
                    var v=ReadVertex(reader,e.Type);
                    switch(e.Usage){case 0:a=v;break;case 3:n=v;break;case 4:u=v;break;case 7:c=v;break;}
                }
                pos.AddRange(a.Take(3));normals.AddRange(n.Take(3));uv.AddRange(u.Take(2));colors.AddRange(c);
                var best=Enumerable.Range(0,wi.Length).OrderByDescending(k=>wi[k]).Take(4).ToArray();float sum=best.Sum(k=>(int)wi[k]);
                foreach(int k in best){weights.Add(sum>0?wi[k]/sum:0);var map=mesh.BoneTableIndex<file.BoneMaps.Length?file.BoneMaps[mesh.BoneTableIndex]:Array.Empty<int>();boneIndices.Add(bi[k]<map.Length?map[bi[k]]:0);}
            }
            reader.BaseStream.Position=file.FileHeader.IndexOffset[0]+mesh.StartIndex*2;
            var indices=new int[mesh.IndexCount];for(int k=0;k<indices.Length;k++)indices[k]=reader.ReadUInt16();
            if(disabledAttributes!=0&&mesh.SubMeshCount>0){var visibleIndices=new List<int>();for(int si=mesh.SubMeshIndex;si<mesh.SubMeshIndex+mesh.SubMeshCount;si++){var sub=file.Submeshes[si];if((sub.AttributeIndexMask&disabledAttributes)!=0)continue;int start=checked((int)(sub.IndexOffset-mesh.StartIndex));visibleIndices.AddRange(indices.Skip(start).Take((int)sub.IndexCount));}Console.WriteLine("VISIBLE INDICES "+indices.Length+" -> "+visibleIndices.Count);indices=visibleIndices.ToArray();}
            meshes.Add(new{positions=pos,normals,uv,colors,weights,boneIndices,indices,material=(int)mesh.MaterialIndex});
        }
        var dto=new{source=p,variant,requestedVariant,attributeMask,attributeNames,disabledAttributes,boneNames,materials=mats,meshes};
        File.WriteAllText(Path.Combine(folder,name+".json"),JsonSerializer.Serialize(dto));
        Console.WriteLine("EXPORTED " + name + " meshes=" + meshes.Count);
    }
    static void Bundle(IEnumerable<string> paths){
        var queue=new Queue<string>(paths);var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while(queue.Count>0){var p=queue.Dequeue();if(!seen.Add(p))continue;var f=data.GetFile(p);if(f==null){Console.WriteLine("MISSING "+p);continue;}SaveRaw(p);
            if(p.EndsWith(".atex")||p.EndsWith(".tex")){
                try{var tf=data.GetFile<TexFile>(p);var fn=Path.Combine(Root,"Effects",p+".png");Directory.CreateDirectory(Path.GetDirectoryName(fn));using var bmp=new Bitmap(tf.Header.Width,tf.Header.Height,PixelFormat.Format32bppArgb);var bd=bmp.LockBits(new Rectangle(0,0,bmp.Width,bmp.Height),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);for(int y=0;y<bmp.Height;y++)Marshal.Copy(tf.ImageData,y*bmp.Width*4,bd.Scan0+y*bd.Stride,bmp.Width*4);bmp.UnlockBits(bd);bmp.Save(fn,ImageFormat.Png);}catch(Exception e){Console.WriteLine("TEXERROR "+p+" "+e.Message);}
            }else if(p.EndsWith(".avfx")||p.EndsWith(".tmb")){
                foreach(System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(f.Data),@"(?:vfx|sound|chara)/[a-zA-Z0-9_./\[\]-]+\.(?:atex|tex|scd|avfx|tmb)"))queue.Enqueue(m.Value.Replace("[SKL_ID]","m0683"));
            }
        }
        WriteProvenance("effects-provenance.json");Console.WriteLine("BUNDLE "+Provenance.Count+" assets");
    }
    static float[] ReadVertex(BinaryReader r,int type)
    {
        var v=new float[]{0,0,0,1};
        if(type<=3){for(int i=0;i<=type;i++)v[i]=r.ReadSingle();}
        else if(type==4||type==7||type==8){for(int i=0;i<4;i++)v[i]=r.ReadByte()/255f;}
        else if(type==13||type==14){for(int i=0;i<(type==13?2:4);i++)v[i]=(float)BitConverter.UInt16BitsToHalf(r.ReadUInt16());}
        else if(type==5||type==6||type==8||type==9){for(int i=0;i<((type==5||type==8)?2:4);i++)v[i]=r.ReadInt16()/(type>=8?32767f:1f);}
        else throw new Exception("Unsupported vertex type "+type);
        return v;
    }
}
// Lumina's complete MDL parser predates the variable bone-table format. Geometry
// lives before that section and vertex/index offsets are absolute in the header.
// This intermediate static export intentionally does not claim animation support.
public class MdlPrefix : MdlFile
{
    public int[][] BoneMaps;
    public override void LoadFile()
    {
        var little=Reader.IsLittleEndian; Reader.IsLittleEndian=BitConverter.IsLittleEndian;
        FileHeader=MdlStructs.ModelFileHeader.Read(Reader); Reader.IsLittleEndian=little;
        VertexDeclarations=new MdlStructs.VertexDeclarationStruct[FileHeader.VertexDeclarationCount];
        for(int i=0;i<VertexDeclarations.Length;i++)VertexDeclarations[i]=MdlStructs.VertexDeclarationStruct.Read(Reader);
        StringCount=Reader.ReadUInt16();Reader.ReadUInt16();Strings=Reader.ReadBytes((int)Reader.ReadUInt32());
        ModelHeader=Reader.ReadStructure<MdlStructs.ModelHeader>();
        ElementIds=new MdlStructs.ElementIdStruct[ModelHeader.ElementIdCount];
        for(int i=0;i<ElementIds.Length;i++)ElementIds[i]=MdlStructs.ElementIdStruct.Read(Reader);
        Lods=Reader.ReadStructuresAsArray<MdlStructs.LodStruct>(3);
        if(ModelHeader.ExtraLodEnabled)ExtraLods=Reader.ReadStructuresAsArray<MdlStructs.ExtraLodStruct>(3);
        Meshes=new MdlStructs.MeshStruct[ModelHeader.MeshCount];
        for(int i=0;i<Meshes.Length;i++)Meshes[i]=MdlStructs.MeshStruct.Read(Reader);
        AttributeNameOffsets=Reader.ReadUInt32Array(ModelHeader.AttributeCount);
        TerrainShadowMeshes=Reader.ReadStructuresAsArray<MdlStructs.TerrainShadowMeshStruct>(ModelHeader.TerrainShadowMeshCount);
        Submeshes=Reader.ReadStructuresAsArray<MdlStructs.SubmeshStruct>(ModelHeader.SubmeshCount);
        TerrainShadowSubmeshes=Reader.ReadStructuresAsArray<MdlStructs.TerrainShadowSubmeshStruct>(ModelHeader.TerrainShadowSubmeshCount);
        MaterialNameOffsets=Reader.ReadUInt32Array(ModelHeader.MaterialCount);
        BoneNameOffsets=Reader.ReadUInt32Array(ModelHeader.BoneCount);
        BoneMaps=new int[ModelHeader.BoneTableCount][];
        if((FileHeader.Version&0xffff)>=6){var counts=new int[BoneMaps.Length];for(int i=0;i<counts.Length;i++){Reader.ReadUInt16();counts[i]=Reader.ReadUInt16();}for(int i=0;i<counts.Length;i++){BoneMaps[i]=Array.ConvertAll(Reader.ReadUInt16Array(counts[i]),x=>(int)x);if(counts[i]%2==1)Reader.ReadUInt16();}}
        else for(int i=0;i<BoneMaps.Length;i++){var table=Reader.ReadUInt16Array(64);int count=Reader.ReadInt32();BoneMaps[i]=Array.ConvertAll(table.Take(count).ToArray(),x=>(int)x);}
        BoneTables=new MdlStructs.BoneTableStruct[ModelHeader.BoneTableCount];
        for(int i=0;i<BoneTables.Length;i++)BoneTables[i]=new MdlStructs.BoneTableStruct{BoneIndex=Array.Empty<ushort>(),BoneCount=0};
        Shapes=Array.Empty<MdlStructs.ShapeStruct>();ShapeMeshes=Array.Empty<MdlStructs.ShapeMeshStruct>();ShapeValues=Array.Empty<MdlStructs.ShapeValueStruct>();SubmeshBoneMap=Array.Empty<ushort>();
    }
}
