"""Exercise the actual Lua plug-in with mocked WoW textures; feed its pixels to --verify."""
from pathlib import Path
here = Path(__file__).resolve().parent
from lupa.lua51 import LuaRuntime
lua=LuaRuntime(encoding=None,unpack_returned_tuples=True,register_builtins=False,register_eval=False)
addon=lua.execute("""
SlashCmdList,PartyLevelGuideSettings={},{}
UIParent={GetEffectiveScale=function() return .8 end}
local frame={SetFrameStrata=function()end,EnableMouse=function()end,SetScale=function()end,
    ClearAllPoints=function()end,SetPoint=function()end,SetSize=function()end,
    SetShown=function(_,on) _G.frameShown=on end}
cells={}
function frame:CreateTexture()
    local t={SetSize=function() end, SetPoint=function(self,a,b,c,x,y)
        self.id=1+x/3+(-y/3)*120 end,
        SetColorTexture=function(self,r,g,b)self.rgb=string.char(math.floor(b*255+.5),math.floor(g*255+.5),math.floor(r*255+.5),255)end,
        Show=function(self) cells[self.id]=self.rgb end, Hide=function(self) cells[self.id]=nil end}
    return t
end
function CreateFrame()return frame end
function print()end
return { Window={Render=function(view) _G.originalCalled=true end}, Game={MapName=function()return '西部荒野' end,
    player={map=40,level=14,x=.55,y=.22,freeSlots=2}}}
""".encode())
lua.eval(b"function(t,addon) assert(loadstring(t))('PartyLevelGuide',addon) end")((here/'Lens.lua').read_bytes(),addon)
lua.execute("""
local addon=...
local view={guideCaption='人类起步',mode='单人路线',steps={
 {id=101,action='W',title='清理荒野',point={map=40,x=.7,y=.4,distance=200},progress=.6,level=14,objective='目标 6/10'},
 {id=202,action='T',title='返回营地',point={map=40,x=.5,y=.3,distance=80},level=14},
 {id=303,action='P',title='下一段旅程',point={map=40,x=.4,y=.33,distance=150},level=15}}}
addon.Window.Render(view)
assert(originalCalled and #cells>50)
SlashCmdList.STARTRAILLENS()
assert(not frameShown and not PartyLevelGuideSettings.starTrail)
SlashCmdList.STARTRAILLENS()
assert(frameShown and PartyLevelGuideSettings.starTrail)
""".encode(),addon)
pixels=bytearray(bytes([34,26,14,255])*800*440)
for idx,color in lua.globals().cells.items():
    x=4+((int(idx)-1)%120)*3
    y=440-28+(int(idx-1)//120)*3
    for row in range(y,y+3):
        pixel=(row*800+x)*4
        pixels[pixel:pixel+12]=color*3
(here/'obj').mkdir(exist_ok=True)
(here/'obj'/'lens.bgra').write_bytes(pixels)
print("PASS Lua 5.1 original Render, lens on/off, sample BGRA frame")

# Load the independent TOC in a fresh environment, with no PartyLevelGuide or Questie.
lua=LuaRuntime(encoding=None,unpack_returned_tuples=True,register_builtins=False,register_eval=False)
state=lua.execute("""
SlashCmdList, cells = {},{}
GetServerTime=function() return 123456 end
UIParent={GetEffectiveScale=function()return .73 end}
GetPhysicalScreenSize=function()return 2560,1600 end
local frame={SetSize=function(_,w,h) ww=w;hh=h end,SetPoint=function(_,_,_,_,x,y) left=x;bottom=y end,ClearAllPoints=function()end,
    SetScale=function(_,v) factor=v end,EnableMouse=function()end,SetFrameStrata=function()end,
    Hide=function() visible=false end,Show=function() visible=true end,
    RegisterEvent=function()end,SetScript=function(_,k,fn)fire=fn end}
function frame:CreateTexture()
    return {SetSize=function(self,w,h) self.pitch=w; assert(w==h) end,SetPoint=function(self,_,_,_,x,y) self.n=1+x/self.pitch-y/self.pitch*ww/self.pitch end,
        SetColorTexture=function(self,r,g,b)self.col=string.char(b*255,g*255,r*255,255)end,
        Show=function(self)cells[self.n]=self.col end, Hide=function(self)cells[self.n]=nil end}
end
function CreateFrame()return frame end
C_Timer={NewTicker=function(s,fn) assert(s==2); tick=fn;return {} end}
function print()end
function UnitName() error("no name access") end
function UnitLevel()return 14 end
function UnitClass()return '战士','WARRIOR' end
function UnitRace() return '人类' end
function UnitFactionGroup()return 'Alliance' end
function UnitXP()return 278 end
function UnitXPMax()return 1000 end
function UnitPowerType()return 1,'RAGE' end
function UnitPower()return 43 end
function UnitPowerMax()return 100 end
function UnitHealth()return 350 end
function UnitHealthMax()return 500 end
function GetNumGroupMembers()return 2 end
function InCombatLockdown()return combat end
C_Map={GetBestMapForUnit=function()return 40 end, GetMapInfo=function()return {name='西部荒野'}end,
    GetPlayerMapPosition=function()return {GetXY=function()return .425,.733 end} end}
questCount=3
C_QuestLog={
    GetNumQuestLogEntries=function()return questCount+1,questCount end,GetMaxNumQuestsCanAccept=function()return 25 end,
    GetInfo=function(i)if i==1 then return {isHeader=true} end
        return {title='任务|测试'..(i-1),questID=99+i,level=13}end,
    IsFailed=function(id)return id==103 end,IsComplete=function(id)return id==102 end,
    GetQuestObjectives=function()return {{text='进度 6/10',numFulfilled=6,numRequired=10,finished=false}}end,
    GetNextWaypoint=function()return 40,.31,.21 end}
C_GossipInfo={GetAvailableQuests=function()return {{questID=501,title='对话中可接',questLevel=15}} end}
return {}
""".encode())
src=here/'StarTrailState'
for file in (src/'StarTrailState.toc').read_text(encoding='utf-8').splitlines():
    if file.endswith('.lua'):
        lua.eval(b"function(t,addon) assert(loadstring(t))('StarTrailState',addon) end")((src/file).read_bytes(),state)
lua.execute(b'fire(nil,"PLAYER_LOGIN"); fire(nil,"GOSSIP_SHOW"); tick(); assert(visible and #cells>20)')
lua.execute(b'assert(ww==96 and hh==40 and left==0 and bottom==0 and math.abs(factor*.73*1600/768-1)<.0001,"expected flush 96 x 40 physical pixels on a 1600p display")')
pixels=bytearray(bytes([34,26,14,255])*800*440)
for idx,color in lua.globals().cells.items():
    x=((int(idx)-1)%48)*2
    y=440-40+(int(idx-1)//48)*2
    for row in range(y,y+2):
        start=(row*800+x)*4
        pixels[start:start+8]=color*2
(here/'obj'/'state.bgra').write_bytes(pixels)
lua.execute(b'SlashCmdList.STARTRAILSTATE("pos 120 32"); assert(left==120 and bottom==32); SlashCmdList.STARTRAILSTATE("pos 0 0"); assert(left==0 and bottom==0)')
print("PASS ST2 compact layout 96x40 at 2560x1600 and adjustable position")
lua.execute(b'SlashCmdList.STARTRAILSTATE(); assert(not visible); SlashCmdList.STARTRAILSTATE(); assert(visible); fire(nil,"GOSSIP_CLOSED"); questCount=25')
pages={}
for _ in range(40):
    packet=state.Sample()
    head=packet.split(b'\n')[0].split(b'|')
    assert len(packet)<=705 and len(head)==24 and head[0]==b'ST2'
    pages.setdefault(int(head[18]),packet)
    if len(pages)==int(head[19]):break
assert 1<len(pages)==int(head[19])
(here/'obj'/'pages.txt').write_bytes(b'\n--\n'.join(pages.values()))
lua.execute(b'questCount=0; combat=true; function issecretvalue(x) return x==350 end')
empty=state.Sample()
assert empty.split(b'|')[12]==b'' and empty.split(b'|')[15]==b'B'
(here/'obj'/'empty.txt').write_bytes(empty)
print('PASS independent ST2: log + gossip + 25 quests over',len(pages),'pages, combat and unavailable values')
