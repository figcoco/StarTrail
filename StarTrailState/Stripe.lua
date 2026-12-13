-- ST2 uses the same colour calibration and packet checksum as ST1.
local _, state = ...
-- Same 960 cells as the original stripe, wrapped before the action bar.
local W, H, PITCH = 48, 20, 2
local palette = { 0, 1/3, 2/3, 1 }
local signature = {0,63,0,63,48,12,3,63,0,21,42,63}
local frame, last, cells, colors = nil, nil, {}, {}

local floor=math.floor
function state.Encode(data)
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

function state.Paint(data)
    assert(#data<=705)
    if not frame then
        frame=CreateFrame("Frame",nil,UIParent)
        frame:SetFrameStrata("DIALOG")
        frame:EnableMouse(false)
    end
    local height=768
    if GetPhysicalScreenSize then
        local _,h=GetPhysicalScreenSize()
        if h and h>0 then height=h end
    end
    local scale=768/height/UIParent:GetEffectiveScale()
    local prefs=StarTrailStateSettings or {}
    local x=math.max(0,math.min(300,floor(tonumber(prefs.left) or 0)))
    local y=math.max(0,math.min(50,floor(tonumber(prefs.bottom) or 0)))
    if frame.scale~=scale or frame.stx~=x or frame.sty~=y then
        frame.scale,frame.stx,frame.sty=scale,x,y
        frame:SetScale(scale)
        frame:ClearAllPoints()
        frame:SetPoint("BOTTOMLEFT",UIParent,"BOTTOMLEFT",x,y)
        frame:SetSize(W*PITCH,H*PITCH)
    end
    frame:Show()
    if last==data then return end
    local values=state.Encode(data)
    for i=1,math.max(#values,#cells) do
        local v=values[i]
        if v~=colors[i] then
            local t=cells[i]
            if not t then
                t=frame:CreateTexture(nil,"ARTWORK")
                if t.SetSnapToPixelGrid then t:SetSnapToPixelGrid(false) end
                if t.SetTexelSnappingBias then t:SetTexelSnappingBias(0) end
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


function state.Hide()
    if frame then frame:Hide() end
end
