"""Run in Blender 5.0 with --disable-autoexec. Never writes the supplied source file."""
import bpy, math, json, hashlib
import numpy as np
from pathlib import Path
from mathutils import Vector, Quaternion

root=Path.cwd(); out=root/'Assets/Characters/PichanNavigator'; art=root/'ArtSource/PichanNavigator'
out.mkdir(parents=True,exist_ok=True); art.mkdir(parents=True,exist_ok=True)
source=Path(bpy.data.filepath)
arm=bpy.data.objects['Pichan_BodyRig']; mesh=bpy.data.objects['Pichan_Body_Final']
assert mesh.find_armature()==arm
report={'source':str(source),'source_sha256':hashlib.sha256(source.read_bytes()).hexdigest(),'bones':len(arm.data.bones),'source_rig_reused':True,'poses':{}}
# Keep original packed artwork in the editable copy. Export a practical 4K base colour for Unity.
mat=mesh.data.materials[0]
bsdf=next(n for n in mat.node_tree.nodes if n.type=='BSDF_PRINCIPLED')
color=bsdf.inputs['Base Color'].links[0].from_node.image
im=color.copy(); im.scale(4096,4096); im.filepath_raw=str(out/'Pichan_BaseColor.png'); im.file_format='PNG'; im.save(); bpy.data.images.remove(im)
report['materials']=[{'from':l.from_node.name,'from_socket':l.from_socket.name,'to':l.to_node.name,'to_socket':l.to_socket.name} for l in mat.node_tree.links]
# Normalize finite skin weights, retaining at most 4 existing bone influences per vertex.
valid={g.index for g in mesh.vertex_groups if g.name in arm.data.bones and arm.data.bones[g.name].use_deform}
changed=0
for v in mesh.data.vertices:
    weights=sorted([(g.group,g.weight) for g in v.groups if g.group in valid and math.isfinite(g.weight) and g.weight>0],key=lambda p:-p[1])[:4]
    if not weights: raise RuntimeError('Unweighted vertex: '+str(v.index))
    total=sum(w for _,w in weights)
    if len([g for g in v.groups if g.group in valid])>4 or abs(total-1)>1e-6:
        for g in list(v.groups): mesh.vertex_groups[g.group].remove([v.index])
        for i,w in weights: mesh.vertex_groups[i].add([v.index],w/total,'REPLACE')
        changed+=1
report['weights_repaired']=changed
# Shared rotation/scale transforms are baked through Blender's object API before animation export.
bpy.ops.object.select_all(action='DESELECT'); arm.select_set(True); mesh.select_set(True)
bpy.context.view_layer.objects.active=arm
bpy.ops.object.transform_apply(location=False,rotation=True,scale=True)
for b in arm.pose.bones: b.matrix_basis.identity(); b.rotation_mode='QUATERNION'
arm.animation_data_clear()
scene=bpy.context.scene; scene.render.fps=30

def turn(name,axis,degrees):
    b=arm.pose.bones['mixamorig:'+name]
    local=b.bone.matrix_local.to_quaternion().inverted() @ Vector(axis)
    b.rotation_quaternion=Quaternion(local,math.radians(degrees))

def pose(t,talk=False):
    for b in arm.pose.bones: b.matrix_basis.identity()
    # Deliberately restrained gestures: this single-surface model includes hair and clothes.
    turn('LeftArm',(0,1,0),58+(.8*math.sin(t*math.tau)))
    turn('RightArm',(0,1,0),-58+(3*math.sin(t*math.tau) if talk else -.8*math.sin(t*math.tau)))
    turn('LeftForeArm',(0,0,1),-10)
    turn('RightForeArm',(0,0,1),15+(7*math.sin(t*math.tau) if talk else 0))
    turn('Spine2',(1,0,0),.5*math.sin(t*math.tau))
    turn('Head',(1,0,0),(2.4 if talk else .6)*math.sin(t*math.tau*2))
    bpy.context.view_layer.update()

for name,talk,frames in [('NavigatorIdle',False,121),('NavigatorTalk',True,91)]:
    action=bpy.data.actions.new(name); action.use_fake_user=True
    arm.animation_data_create(); arm.animation_data.action=action
    for frame in range(1,frames+1):
        pose((frame-1)/(frames-1),talk)
        for b in arm.pose.bones: b.keyframe_insert(data_path='rotation_quaternion',frame=frame,group=b.name)
    # Linear samples retain the exact matching start/end pose for a seamless loop.
    for slot in action.slots:
        for layer in action.layers:
            for strip in layer.strips:
                bag=strip.channelbag(slot)
                if bag:
                    for curve in bag.fcurves:
                        for key in curve.keyframe_points: key.interpolation='LINEAR'

# Numerical deformation checks at resting arms, speaking and a bent knee.
arm.animation_data.action=None
mesh.data.calc_loop_triangles()
verts=np.array([mesh.matrix_world@v.co for v in mesh.data.vertices]); edges=np.array([e.vertices[:] for e in mesh.data.edges])
lengths=np.linalg.norm(verts[edges[:,0]]-verts[edges[:,1]],axis=1)
def audit(name):
    bpy.context.view_layer.update()
    evaluated=mesh.evaluated_get(bpy.context.evaluated_depsgraph_get()); m=evaluated.to_mesh()
    xyz=np.array([mesh.matrix_world@v.co for v in m.vertices]); evaluated.to_mesh_clear()
    assert np.isfinite(xyz).all()
    new=np.linalg.norm(xyz[edges[:,0]]-xyz[edges[:,1]],axis=1)
    report['poses'][name]={'finite':True,'max_edge_added_m':float(np.max(new-lengths)),'edges_added_over_5cm':int(np.sum(new-lengths>.05)), 'min':xyz.min(axis=0).tolist(),'max':xyz.max(axis=0).tolist()}
    assert np.max(new-lengths)<.08, 'Excessive deformation in '+name
pose(0); audit('idle')
pose(.25,True); audit('talk')
pose(0); turn('LeftUpLeg',(1,0,0),-25); turn('LeftLeg',(1,0,0),40); audit('knee_test')
for b in arm.pose.bones: b.matrix_basis.identity()
bpy.context.view_layer.update()
bpy.ops.object.select_all(action='DESELECT'); mesh.select_set(True); arm.select_set(True); bpy.context.view_layer.objects.active=arm
bpy.ops.export_scene.fbx(filepath=str(out/'Pichan_Navigator.fbx'),use_selection=True,object_types={'MESH','ARMATURE'},add_leaf_bones=False,
    apply_unit_scale=True,apply_scale_options='FBX_SCALE_UNITS',axis_forward='-Z',axis_up='Y',bake_space_transform=False,
    bake_anim=True,bake_anim_use_all_actions=True,bake_anim_use_nla_strips=False,bake_anim_simplify_factor=0,
    use_mesh_modifiers=True,path_mode='STRIP')
scene.frame_start=1;scene.frame_end=121; arm.animation_data.action=bpy.data.actions['NavigatorIdle'];scene.frame_set(1)
bpy.ops.wm.save_as_mainfile(filepath=str(art/'Pichan_Navigator_Rigged.blend'))
report['fbx']=str(out/'Pichan_Navigator.fbx');report['blend']=str(art/'Pichan_Navigator_Rigged.blend')
report['limitations']=['No facial blendshapes or lip sync','No full five-finger rig','Hair follows existing skin weights; no secondary physics','Generic rig and authored clips; not a retargeted Humanoid avatar']
(art/'rig_validation.json').write_text(json.dumps(report,indent=2))
scene.render.engine='CYCLES';scene.cycles.samples=16;scene.cycles.use_denoising=True
scene.render.resolution_x=640;scene.render.resolution_y=840;scene.render.resolution_percentage=100
scene.camera=bpy.data.objects['Front | full body']
for action,frame,label in [('NavigatorIdle',1,'idle'),('NavigatorTalk',23,'talk')]:
    arm.animation_data.action=bpy.data.actions[action];scene.frame_set(frame)
    scene.render.filepath=str(art/(label+'_preview.png'));bpy.ops.render.render(write_still=True)
print('PICHAN_EXPORT_AND_VALIDATION_COMPLETE')
