-- StarTrailState: snapshot API values in log order. No route scoring or game actions.
local _, state = ...
local ticker, rev, roster, epoch, page, hold = nil, 0, "", 0, 1, 0
local dialog, warned
local session = ("%d"):format(GetServerTime() % 100000000)
local floor=math.floor
local function public(value)
    if issecretvalue and issecretvalue(value) then return nil end
    return value
end
local function read(fn,...)
    if type(fn)~="function" then return nil end
    local ok,a,b,c,d,e=pcall(fn,...)
    if ok then return public(a),public(b),public(c),public(d),public(e) end
    return nil
end
local function num(value,hi)
    local v=tonumber(public(value))
    if v and v>=0 and v<=hi then return floor(v) end
    return nil
end
local function label(value,limit)
    local s=tostring(public(value) or ""):gsub("|c%x%x%x%x%x%x%x%x",""):gsub("|r",""):gsub("[|%c]"," ")
    if #s<=limit then return s end
    local n=limit+1
    while n>1 and s:byte(n)>=128 and s:byte(n)<192 do n=n-1 end
    return s:sub(1,n-1)
end
local function pct(value,maximum)
    value,maximum=tonumber(value),tonumber(maximum)
    if not value or not maximum or maximum<=0 or value<0 then return "" end
    return math.min(100,floor(100*value/maximum))
end
local function xy(x,y)
    if type(x)~="number" or type(y)~="number" or not (x>=0 and x<=1 and y>=0 and y<=1) or (x==0 and y==0) then return "","" end
    return ("%.1f"):format(x*100),("%.1f"):format(y*100)
end

local function quests()
    local q=C_QuestLog
    local lines,seen,ids={},{},{}
    local n,total=read(q.GetNumQuestLogEntries)
    assert(type(n)=="number","log pending")
    local cap=read(q.GetMaxNumQuestsCanAccept)
    local function add(id,title,level,phase)
        id=num(id,9999999)
        if not id or id==0 or seen[id] then return end
        seen[id]=true
        local done,needed,note=0,0,""
        if phase=="W" then
            for _,o in ipairs(read(q.GetQuestObjectives,id) or {}) do
                local need=num(o.numRequired,999999) or 0
                local have=num(o.numFulfilled,999999)
                if need>0 and have then
                    done=done+math.min(have,need)
                    needed=needed+need
                end
                if note=="" and not public(o.finished) then note=label(o.text,54) end
            end
        end
        local map,x,y
        if phase=="W" or phase=="T" then map,x,y=read(q.GetNextWaypoint,id) end
        x,y=xy(x,y)
        local tag=read(q.GetQuestTagInfo,id)
        local name=label(title,54)
        if name=="" then name="#"..id end
        lines[#lines+1]=table.concat({id,phase,num(level,255) or 0,pct(done,needed),name,note,
            num(map,9999999) or 0,x,y,tag and public(tag.tagID)==1 and 1 or 0},"|")
        ids[#ids+1]=id..phase
    end
    for i=1,n do
        local row=read(q.GetInfo,i)
        if row and not row.isHeader and not row.isHidden and public(row.questID) then
            local id=row.questID
            local phase=read(q.IsFailed,id) and "X" or read(q.IsComplete,id) and "T" or "W"
            add(id,row.title,row.level,phase)
        end
    end
    local logged=#lines
    if dialog=="GOSSIP_SHOW" then
        for _,entry in ipairs(read(C_GossipInfo and C_GossipInfo.GetAvailableQuests) or {}) do
            add(entry.questID,entry.title,entry.questLevel or entry.level,"P")
        end
    elseif dialog=="QUEST_GREETING" then
        for i=1,(read(GetNumAvailableQuests) or 0) do
            local _,_,_,_,id=read(GetAvailableQuestInfo,i)
            add(id,read(GetAvailableTitle,i),read(GetAvailableLevel,i),"P")
        end
    end
    -- Limit the packet by bytes, never split a row across pages.
    local pages={""}
    for i,line in ipairs(lines) do
        if #pages[#pages]+#line+1>520 then
            pages[#pages+1]=""
            ids[i]=":"..ids[i]
        end
        pages[#pages]=pages[#pages].."\n"..line
    end
    local free=cap and total and math.max(0,cap-total) or ""
    return pages,table.concat(ids,","),free,#lines,logged,num(total,999) or ""
end

function state.Sample()
    local pages,signature,free,count,logged,total=quests()
    local map=read(C_Map.GetBestMapForUnit,"player") or 0
    local info=read(C_Map.GetMapInfo,map)
    local pos=read(C_Map.GetPlayerMapPosition,map,"player")
    local x,y="",""
    if pos then x,y=xy(read(pos.GetXY,pos)) end
    local flag=read(UnitIsDeadOrGhost,"player") and "D" or read(InCombatLockdown) and "B" or "N"
    local size=math.max(1,read(GetNumGroupMembers) or 0)
    local role=size==1 and "S" or read(UnitIsGroupLeader,"player") and "L" or "M"
    local level=num(read(UnitLevel,"player"),255)
    if not level or level==0 then return nil end
    local power,kind=read(UnitPowerType,"player")
    local class=read(UnitClass,"player")
    local faction=read(UnitFactionGroup,"player")
    local race=read(UnitRace,"player")
    local key=table.concat({map,level,role,size,signature},"/")
    if key~=roster then
        roster=key
        epoch=(epoch+1)%1000000
        page,hold=1,0
    elseif hold>=3 then
        page=page%#pages+1
        hold=0
    end
    hold=hold+1
    rev=(rev+1)%65536
    local head=table.concat({"ST2",level,map,label(info and info.name or read(GetZoneText),36),x,y,free,role,
        label(class,18),rev,label(faction,12),pct(read(UnitXP,"player"),read(UnitXPMax,"player")),
        pct(read(UnitHealth,"player"),read(UnitHealthMax,"player")),label(kind,16),
        pct(read(UnitPower,"player",power),read(UnitPowerMax,"player",power)),flag,size,
        session.."-"..epoch,page,#pages,count,logged,total,label(race,18)},"|")
    return head..pages[page]
end

local function update()
    if StarTrailStateSettings and StarTrailStateSettings.enabled==false then state.Hide();return end
    local ok,data=pcall(state.Sample)
    if ok and data and #data<=705 then state.Paint(data);warned=false
    else
        state.Hide()
        if not warned then print("星径状态：等待角色与任务日志就绪。") end
        warned=true
    end
end
local events=CreateFrame("Frame")
events:SetScript("OnEvent",function(_,event)
    if event=="PLAYER_LOGIN" then
        if type(StarTrailStateSettings)~="table" then StarTrailStateSettings={} end
        if not ticker then ticker=C_Timer.NewTicker(2,update) end
        update()
    elseif event=="GOSSIP_SHOW" or event=="QUEST_GREETING" then dialog=event
    elseif event=="GOSSIP_CLOSED" or event=="QUEST_FINISHED" or event=="PLAYER_ENTERING_WORLD" then dialog=nil end
end)
for _,event in ipairs({"PLAYER_LOGIN","GOSSIP_SHOW","QUEST_GREETING","GOSSIP_CLOSED","QUEST_FINISHED","PLAYER_ENTERING_WORLD"}) do
    events:RegisterEvent(event)
end
SLASH_STARTRAILSTATE1="/ststate"
SlashCmdList.STARTRAILSTATE=function(message)
    message=(message or ""):lower():match("^%s*(.-)%s*$")
    if message~="" then
        local x,y=message:match("^pos%s+(%d+)%s+(%d+)$")
        x,y=tonumber(x),tonumber(y)
        if not x or not y or x>300 or y>50 then
            print("星径状态 · /ststate pos 左距(0-300) 底距(0-50)，贴角：/ststate pos 0 0")
            return
        end
        StarTrailStateSettings.left,StarTrailStateSettings.bottom=x,y
        StarTrailStateSettings.enabled=true
        update()
        print("星径状态 · 左距 "..x.."，底距 "..y)
        return
    end
    StarTrailStateSettings.enabled=StarTrailStateSettings.enabled==false
    update()
    print("星径状态 · 数据条"..(StarTrailStateSettings.enabled and "已开启" or "已关闭"))
end
