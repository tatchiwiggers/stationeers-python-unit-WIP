#python
# ============================================================
#  DEMO BASE CONTROLLER  -  shows off Python Unit highlighting
#  d0 = Daylight Sensor   d1 = Gas Sensor   d2 = Lights
#  d3 = Heater            d4 = Station Battery
# ============================================================

# --- tunables ---------------------------------------------
PANEL = -539224550          # StructureSolarPanelDual hash
TARGET_C = 22.0             # desired room temperature
NIGHT_CHARGE = 0.25         # don't run lights below 25% battery
h_off = 0                   # horizontal calibration offset

# --- read the world ---------------------------------------
sun_h = d0.Horizontal
sun_v = d0.Vertical
is_day = d0.Activate        # 1 while the sun is up
temp = d1.Temperature - 273.15
charge = d4.Ratio           # 0.0 .. 1.0
panels = count(PANEL)       # how many panels are on the network

# --- 1. solar tracking ------------------------------------
if is_day and panels > 0:
    all(PANEL).Horizontal = (sun_h + h_off) % 360
    all(PANEL).Vertical = sun_v
    debug("tracking sun")
else:
    all(PANEL).Vertical = 90        # park flat at night
    debug("panels parked")

# --- 2. lights: only when dark AND we can spare the power --
if not is_day and charge > NIGHT_CHARGE:
    d2.On = True
elif charge <= NIGHT_CHARGE:
    d2.On = False
    debug("battery low - lights off")
else:
    d2.On = False

# --- 3. temperature regulation ----------------------------
error = TARGET_C - temp
if abs(error) < 0.5:
    d3.On = False               # close enough, idle
elif error > 0:
    d3.On = True                # too cold -> heat
    debug("heating")

# --- 4. a loop + math, just to show more tokens -----------
avg = 0.0
for i in range(int(panels)):
    avg = avg + 1
power_pct = round(charge * 100, 1)
reserve = max(0, min(100, power_pct))
print("battery " + str(reserve) + "%")   # print is an alias for debug

# persist a tick counter across runs
mem['ticks'] = mem['ticks'] + 1
