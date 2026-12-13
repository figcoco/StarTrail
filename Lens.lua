-- Optional last file of PartyLevelGuide. Display only: no player input, no messaging.
local _, addon = ...
local lens = {}
addon.StarTrail = lens
local W, H, PITCH = 120, 8, 3
local palette = { 0, 1/3, 2/3, 1 }
local signature = {0,63,0,63,48,12,3,63,0,21,42,63}
local frame, last, cells, colors = nil, nil, {}, {}
local revision = 0
local floor = math.floor

local function clean(s, max)
    s = tostring(s or ""):gsub("|c%x%x%x%x%x%x%x%x", ""):gsub("|r",""):gsub("[|%c]", " ")
    if #s <= max then return s end
    local n = max + 1
    while n > 1 and s:byte(n) >= 128 and s:byte(n) < 192 do n = n - 1 end
    return s:sub(1,n-1)
end

local function pos(value)
    if not value then return "" end
    return ("%.1f"):format(value*100)
end

function lens.Payload(view, player)
    local zone = addon.Game.MapName(player.map)
    local mode = view.mode or ""
    local group = mode:find("跟随队长",1,true) and "F" or (mode:find("队长路线",1,true) and "L" or "S")
    local data = table.concat({"ST1",player.level,player.map or 0,clean(zone,42),pos(player.x),pos(player.y),
        player.freeSlots or 0,group,clean(view.guideCaption,48),revision}, "|")
    for i=1,math.min(6,#view.steps) do
        local s = view.steps[i]
        local p = s.point or {}
        local note = s.personal or s.objective or p.label or s.reason
        local distance = p.distance or (p.map and p.x and addon.Game.Distance and addon.Game.Distance(player,p))
        local row = table.concat({s.id,s.action,clean(s.title,54),p.map or 0,
            p.map and p.map ~= player.map and clean(addon.Game.MapName(p.map),33) or "",
            pos(p.x),pos(p.y),distance and floor(distance+0.5) or "",
            s.progress and floor(s.progress*100+0.5) or "",math.max(0,tonumber(s.level) or 0),s.elite and 1 or 0,
            clean(note,i==1 and 60 or 36)}, "|")
        if #data + #row + 1 > 705 then break end
        data = data .. "\n" .. row
    end
    return data
end

function lens.Encode(data)
    local a,b = 0,0
    for i=1,#data do
        a = (a + data:byte(i)) % 255
        b = (b + a) % 255
    end
    local bytes=string.char(floor(#data/256),#data%256,a,b)..data
    local out={}
    for i,v in ipairs(signature) do out[i]=v end
    for i=1,#bytes,3 do
        local v=(bytes:byte(i)*256+(bytes:byte(i+1) or 0))*256+(bytes:byte(i+2) or 0)
        out[#out+1]=floor(v/262144)
        out[#out+1]=floor(v/4096)%64
        out[#out+1]=floor(v/64)%64
        out[#out+1]=v%64
    end
    return out
end

local function paint(data)
    if not frame then
        frame=CreateFrame("Frame",nil,UIParent)
        frame:SetFrameStrata("DIALOG")
        frame:EnableMouse(false)
    end
    local scale=UIParent:GetEffectiveScale()
    if frame.scale~=scale then
        frame.scale=scale
        frame:SetScale(1/scale)
        frame:ClearAllPoints()
        frame:SetPoint("BOTTOMLEFT",UIParent,"BOTTOMLEFT",4,4)
        frame:SetSize(W*PITCH,H*PITCH)
    end
    if last==data then return end
    local values=lens.Encode(data)
    for i=1,math.max(#values,#cells) do
        local v=values[i]
        if v~=colors[i] then
            local t=cells[i]
            if not t then
                t=frame:CreateTexture(nil,"ARTWORK")
                t:SetSize(PITCH,PITCH)
                t:SetPoint("TOPLEFT",frame,"TOPLEFT",((i-1)%W)*PITCH,-floor((i-1)/W)*PITCH)
                cells[i]=t
            end
            if v then
                t:SetColorTexture(palette[floor(v/16)+1],palette[floor(v/4)%4+1],palette[v%4+1],1)
                t:Show()
            else t:Hide() end
            colors[i]=v
        end
    end
    last=data
end

local original=addon.Window.Render
addon.Window.Render=function(view)
    original(view)
    if PartyLevelGuideSettings.starTrail==false or not addon.Game.player then return end
    revision=(revision+1)%65536
    paint(lens.Payload(view,addon.Game.player))
end
SLASH_STARTRAILLENS1="/stlens"
SlashCmdList.STARTRAILLENS=function()
    local on=PartyLevelGuideSettings.starTrail==false
    PartyLevelGuideSettings.starTrail=on
    if frame then frame:SetShown(on) end
    print("星径 · 画面数据条"..(on and "已开启" or "已关闭"))
end
