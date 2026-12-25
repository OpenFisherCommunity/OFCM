"""RF4 CN 4.0.25034. Pack already-authored map artwork; never write an input file."""
from __future__ import annotations
from pathlib import Path
import copy, hashlib, json, struct, tempfile
import UnityPy
from PIL import Image

RESOURCES = "ea1ad1937f0b849e8839a84e32611075aa3a2403a6d32a7253e666a5e01b2885"
MAPS = "bb896dab75afa0643f596a297ba9ebe198685bb5ba5aa1a9d8354a0adc6d8d33"
ZH = 14112
PREFAB = "assets/gfx/maps/papermap_north_sea.prefab"
IMAGES = (("card",550,310,"previews/{}"),("banner",780,120,"ui/textures/banner_{}"),
          ("hero",2048,1152,"ui/textures/{}_0"))


def require(test, message):
    if not test:
        raise ValueError(message)


def sha(p):
    with Path(p).open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def payload(path,width,height,alpha=False):
    # Decode source pixels into Unity's bottom-up RGB24 storage. No resizing or resampling.
    with Image.open(path) as img:
        require(img.format=="PNG" and img.size==(width,height),f"Expected {width}x{height} PNG: {path}")
        require(img.mode in ("RGB","RGBA"),f"Unsupported PNG format: {path}")
        if alpha:
            require(img.mode=="RGBA" and img.getextrema()[3][1]>0, f"Expected a visible RGBA map preview: {path}")
            return img.tobytes("raw","RGBA",0,-1)
        if img.mode=="RGBA":
            require(img.getextrema()[3]==(255,255),f"Transparent map art is not supported: {path}")
        return img.convert("RGB").tobytes("raw","RGB",0,-1)


def allocate(occupied, count):
    # Unity object references are local to the file. They have no relation to catalog numericId.
    start=max([0]+[i for i in occupied if 0<i<(1<<63)-count])+1
    if start+count>=1<<63 or any(start+i in occupied for i in range(count)):
        start=1
        while any(start+i in occupied for i in range(count)):start+=count
    return range(start,start+count)


def single_asset(path):
    return next(iter(UnityPy.load(path.read_bytes()).files.values()))


def localized(rows):
    names={}
    for row in rows:
        for key,title,description in [(row["key"],row["name"],row["description"]),
                                      (row["navigationKey"],row["name"]+"水域","")]:
            require(key not in names, f"Duplicate localization: {key}")
            names[key]=dict(systemId=key,name=title,description=description,hidden=False)
        if row.get("paper"):
            key=row["paper"]["systemId"]
            require(key not in names,f"Duplicate paper map: {key}")
            names[key]=dict(systemId=key,name=row["name"]+"纸质地图",description=row["name"]+"水域及水深图",hidden=False)
    return names


def add_textures(source,out,rows):
    require(sha(source)==RESOURCES, "Unexpected original resources.assets")
    f=single_asset(source)
    h=f.header
    require(h.version==22 and h.endian=="<" and source.stat().st_size==h.file_size,"Unexpected resource file structure")
    loc=f.objects[ZH]
    raw=loc.get_raw_data()
    require(raw[:9]==b"\x05\0\0\0zh_CN" and raw.count(b'"items":{')==1,"Unknown Chinese locale format")
    old=json.loads(loc.read_typetree()["m_Script"].lstrip("\ufeff"))
    names=localized(rows)
    require(not set(k.casefold() for k in old["items"]).intersection(k.casefold() for k in names),"Original locale key already exists")
    pos=raw.index(b'"items":{')+len(b'"items":{')
    length=struct.unpack_from("<I",raw,12)[0]
    addition=json.dumps(names,ensure_ascii=False,separators=(",",":"))[1:-1].encode("utf8")+b","
    addition+=b" "*(-len(addition)%8)
    locale=raw[:12]+struct.pack("<I",length+len(addition))+raw[16:pos]+addition+raw[pos:]
    with source.open("rb") as stream: header=bytearray(stream.read(h.data_offset))
    record=lambda o:struct.pack("<qqIi",o.path_id,o.byte_start-h.data_offset,o.byte_size,o.type_id)
    table=header.index(record(next(iter(f.objects.values()))))
    n=len(f.objects)
    require(struct.unpack_from("<I",header,table-4)[0]==n,"Unknown object count")
    for i,o in enumerate(f.objects.values()):
        idx=table+i*24
        require(header[idx:idx+24]==record(o),"Unexpected asset table layout")
        if o.path_id==ZH:struct.pack_into("<I",header,idx+16,len(locale))
        elif o.byte_start>loc.byte_start:struct.pack_into("<q",header,idx+8,o.byte_start-h.data_offset+len(addition))
    preview_count=sum(bool((r.get("paper") or {}).get("preview")) for r in rows)
    ids=iter(allocate(f.objects,len(rows)*3+preview_count))
    textures={}
    tableAppend=bytearray()
    tail=bytearray()
    base_size=h.file_size-h.data_offset+len(addition)
    for row in rows:
        specs=[(row[field],w,height,pattern.format(row["key"]),False) for field,w,height,pattern in IMAGES]
        paper=row.get("paper")
        if paper and paper.get("preview"):
            specs.append((paper["preview"],512,512,"previews/"+paper["systemId"],True))
        for source_png,w,height,path,alpha in specs:
            pid=next(ids)
            obj=copy.copy(f.objects[3684])
            meta=obj.read_typetree()
            require(meta["m_TextureFormat"]==3 and meta["m_MipCount"]==1,"Unexpected RGB24 template")
            rgb=payload(source_png,w,height,alpha)
            if alpha:
                meta.update(m_TextureFormat=4,m_AlphaIsTransparency=True)
            meta.update(m_Name=path.split("/")[-1],m_Width=w,m_Height=height,m_CompleteImageSize=len(rgb),
                        m_StreamData=dict(offset=0,size=0,path=""))
            meta["image data"]=rgb
            obj.save_typetree(meta)
            tail.extend(bytes(-(base_size+len(tail))%8))
            tableAppend.extend(struct.pack("<qqIi",pid,base_size+len(tail),len(obj.data),obj.type_id))
            tail.extend(obj.data)
            textures[path]=(pid,w,height,hashlib.sha256(rgb).digest(),4 if alpha else 3)
    end=table+n*24
    old_end=48+h.metadata_size
    require(end<=old_end<=h.data_offset and not any(header[old_end:]),"Unexpected resource padding")
    metadata=h.metadata_size+len(tableAppend)
    data_start=(48+metadata+15)&~15
    header=header[:end]+tableAppend+header[end:old_end]+bytes(data_start-48-metadata)
    struct.pack_into("<I",header,table-4,n+len(textures))
    struct.pack_into(">IQQ",header,20,metadata,data_start+base_size+len(tail),data_start)
    def transfer(stream,dst,size):
        while size:
            block=stream.read(min(size,2**20))
            require(block,"Short resource input")
            dst.write(block);size-=len(block)
    with out.open("xb") as dst,source.open("rb") as stream:
        dst.write(header)
        stream.seek(h.data_offset)
        transfer(stream,dst,loc.byte_start-h.data_offset)
        dst.write(locale)
        stream.seek(loc.byte_start+len(raw))
        transfer(stream,dst,h.file_size-stream.tell())
        dst.write(tail)
    # Verify the original body before and after the one locale edit, including every unknown object.
    with source.open("rb") as a, out.open("rb") as b:
        for start,dest,size in [(h.data_offset,data_start,loc.byte_start-h.data_offset),
                                (loc.byte_start+len(raw),data_start+loc.byte_start-h.data_offset+len(locale),h.file_size-loc.byte_start-len(raw))]:
            a.seek(start);b.seek(dest)
            while size:
                count=min(2**20,size)
                require(a.read(count)==b.read(count),"An original resource changed")
                size-=count
    del loc, f, obj
    check=single_asset(out)
    after=json.loads(check.objects[ZH].read_typetree()["m_Script"].lstrip("\ufeff"))
    require(after["items"]=={**old["items"],**names},"Locale round trip failed")
    require(len(check.objects)==n+len(textures),"Resource count mismatch")
    for key,(pid,w,height,expected,fmt) in textures.items():
        meta=check.objects[pid].read_typetree()
        require(meta["m_TextureFormat"]==fmt,"Wrong native texture format: "+key)
        require(meta["m_Name"]==key.split("/")[-1] and meta["m_Width"]==w and meta["m_Height"]==height and
                hashlib.sha256(bytes(meta["image data"])).digest()==expected,"Travel image mismatch: "+key)
    return {key:pid for key,(pid,*_) in textures.items()}


def add_charts(source,out,rows):
    require(sha(source)==MAPS,"Unexpected original paper map file")
    env=UnityPy.load(source.read_bytes())
    bundle,=[x for x in env.objects if x.type.name=="AssetBundle"]
    f=bundle.assets_file
    old={i:hashlib.sha256(o.get_raw_data()).digest() for i,o in f.objects.items() if i!=bundle.path_id}
    olddata=bundle.read_typetree()
    data=copy.deepcopy(olddata)
    template=dict(data["m_Container"])[PREFAB]
    gid=template["asset"]["m_PathID"]
    go=f.objects[gid].read_typetree()
    tr,mono=[r["component"]["m_PathID"] for r in go["m_Component"]]
    tex=f.objects[mono].read_typetree()["texturePapermap"]["m_PathID"]
    chosen=[r for r in rows if r.get("paper")]
    slots=iter(allocate(f.objects,4*len(chosen)))
    chart_data={}
    taken={v.casefold() for v,_ in data["m_Container"]}
    for row in chosen:
        cfg=row["paper"]
        item=cfg["systemId"]
        entry="assets/gfx/maps/"+item+".prefab"
        require(entry not in taken,"Duplicate chart: "+entry)
        taken.add(entry)
        ids={pid:next(slots) for pid in (gid,tr,mono,tex)}
        def link(obj):
            if isinstance(obj,dict):
                if obj.get("m_FileID")==0 and obj.get("m_PathID") in ids:obj["m_PathID"]=ids[obj["m_PathID"]]
                else:
                    for child in obj.values():link(child)
            elif isinstance(obj,list):
                for child in obj:link(child)
            return obj
        for pid,slot in ids.items():
            obj=copy.copy(f.objects[pid]);obj.path_id=slot
            value=link(obj.read_typetree())
            if pid==gid:value["m_Name"]=item
            if pid==mono:value.update(texturePapermapScale=cfg["scale"],texturePapermapOffset=dict(x=cfg["offsetX"],y=cfg["offsetY"]))
            if pid==tex:
                rgb=payload(cfg["source"],2048,2048)
                value.update(m_Name="map_"+row["key"],m_TextureFormat=3,m_MipCount=1,m_CompleteImageSize=len(rgb),
                             m_StreamData=dict(offset=0,size=0,path=""))
                value["image data"]=rgb
                chart_data[entry]=(cfg,row["key"],hashlib.sha256(rgb).digest(),ids)
            obj.save_typetree(value);f.objects[slot]=obj
        start=template["preloadIndex"];count=template["preloadSize"]
        record=link(copy.deepcopy(template));record["preloadIndex"]=len(data["m_PreloadTable"])
        data["m_PreloadTable"].extend(link(copy.deepcopy(olddata["m_PreloadTable"][start:start+count])))
        data["m_Container"].append((entry,record))
    data["m_Container"].sort(key=lambda x:x[0])
    bundle.save_typetree(data)
    with out.open("xb") as stream:stream.write(env.file.save(packer="lz4"))
    check=UnityPy.load(out.read_bytes())
    new={o.path_id:o for o in check.objects}
    require(len(new)==len(old)+1+4*len(chosen),"Unexpected chart object count")
    for pid,h in old.items():require(hashlib.sha256(new[pid].get_raw_data()).digest()==h,"Original chart changed")
    for file,obj in env.file.files.items():
        if file.endswith("resS"):require(obj.bytes==check.file.files[file].bytes,"Original chart data changed")
    readback=new[bundle.path_id].read_typetree()
    require([r for r in readback["m_Container"] if r[0] not in chart_data]==olddata["m_Container"],"Original chart entries changed")
    require(readback["m_PreloadTable"][:len(olddata["m_PreloadTable"])]==olddata["m_PreloadTable"],"Original preload entries changed")
    for entry,(cfg,key,expected,ids) in chart_data.items():
        obj_id=dict(readback["m_Container"])[entry]["asset"]["m_PathID"]
        obj=new[obj_id].read_typetree()
        require(obj["m_Name"]==cfg["systemId"] and obj_id==ids[gid],"Wrong chart item")
        settings=new[obj["m_Component"][1]["component"]["m_PathID"]].read_typetree()
        require(abs(settings["texturePapermapScale"]-cfg["scale"])<1e-5 and
                all(abs(settings["texturePapermapOffset"][axis]-cfg[field])<1e-4 for axis,field in (("x","offsetX"),("y","offsetY"))),
                "Wrong map coordinates")
        texture=new[settings["texturePapermap"]["m_PathID"]].read_typetree()
        require(texture["m_Name"]=="map_"+key and hashlib.sha256(bytes(texture["image data"])).digest()==expected,"Wrong chart pixels")


def merge_media(request, env):
    rows=request.get("media",[])
    if not rows:return {}
    output=Path(request["output"]).resolve()
    inputs=[request["resourceBase"]]+([request["chartBase"]] if request.get("chartBase") else [])
    require(all(Path(p).resolve()!=Path(str(output)+ext) for p in inputs for ext in ("",".resources",".maps")),"Output collides with input")
    reader,=[o for o in env.objects if o.type.name=="ResourceManager"]
    values=reader.read_typetree()
    container=values["m_Container"]
    owned={k.casefold() for k,_ in container}
    entries={}
    with tempfile.TemporaryDirectory(dir=output.parent,prefix="media_") as tmp:
        resources=Path(tmp)/"resources.assets"
        textures=add_textures(Path(request["resourceBase"]),resources,rows)
        for key,pid in textures.items():
            require(key.casefold() not in owned,"Occupied travel art: "+key)
            owned.add(key.casefold())
            container.append((key,dict(m_FileID=6,m_PathID=pid)))
        entries["resourceSha256"]=sha(resources)
        if request.get("chartBase"):
            charts=Path(tmp)/"maps"
            add_charts(Path(request["chartBase"]),charts,rows)
            entries["chartSha256"]=sha(charts)
            charts.replace(str(output)+".maps")
        resources.replace(str(output)+".resources")
    container.sort(key=lambda x:x[0])
    reader.save_typetree(values)
    entries["artBindings"]=textures
    return entries


def verify_bindings(output,media):
    if not media:return
    env=UnityPy.load(str(output))
    manager,=[o for o in env.objects if o.type.name=="ResourceManager"]
    container=manager.read_typetree()["m_Container"]
    for key,pid in media["artBindings"].items():
        require([ref for name,ref in container if name==key]==[dict(m_FileID=6,m_PathID=pid)],"Broken travel art link: "+key)
