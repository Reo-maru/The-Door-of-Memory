import bpy, json, math
from pathlib import Path
result={'version':bpy.app.version_string,'file':bpy.data.filepath,'objects':[],'images':[]}
for ob in bpy.context.scene.objects:
    item={'name':ob.name,'type':ob.type,'location':list(ob.location),'rotation':list(ob.rotation_euler),'scale':list(ob.scale),'dimensions':list(ob.dimensions),'hidden':ob.hide_render}
    if ob.type=='ARMATURE':
        item['bones']=[{'name':b.name,'parent':b.parent.name if b.parent else None,'head':list(b.head_local),'tail':list(b.tail_local),'deform':b.use_deform} for b in ob.data.bones]
        item['pose']=[{'name':b.name,'matrix':list(v for row in b.matrix_basis for v in row)} for b in ob.pose.bones if not all(abs(b.matrix_basis[i][j]-(1 if i==j else 0))<1e-5 for i in range(4) for j in range(4))]
    if ob.type=='MESH':
        item['vertices']=len(ob.data.vertices);item['faces']=len(ob.data.polygons)
        item['groups']=[g.name for g in ob.vertex_groups]
        item['modifiers']=[{'type':m.type,'object':getattr(getattr(m,'object',None),'name',None)} for m in ob.modifiers]
        arm=ob.find_armature(); valid={g.index for g in ob.vertex_groups if arm and g.name in arm.data.bones and arm.data.bones[g.name].use_deform}
        weights=[[g.weight for g in v.groups if g.group in valid and g.weight>0] for v in ob.data.vertices]
        item['weights']={'unweighted':sum(not w for w in weights),'over4':sum(len(w)>4 for w in weights),'sum_error':max(abs(sum(w)-1) for w in weights),'nonfinite':sum(any(not math.isfinite(a) for a in w) for w in weights)}
        item['materials']=[]
        for mat in ob.data.materials:
            item['materials'].append({'name':mat.name,'nodes':[{'name':n.name,'type':n.type,'image':n.image.name if n.type=='TEX_IMAGE' and n.image else None} for n in mat.node_tree.nodes] if mat.use_nodes else []})
    result['objects'].append(item)
for im in bpy.data.images: result['images'].append({'name':im.name,'size':list(im.size),'path':im.filepath,'packed':bool(im.packed_file)})
Path('ArtSource/PichanNavigator/source_inspection.json').write_text(json.dumps(result,indent=2))
print('MODEL_INSPECTION_DONE')
