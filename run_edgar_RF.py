# ===== regional_NOx_RF_T_attribution.py =====
import xarray as xr
import numpy as np
import os

from core_fct.mod_process import OSCAR
from core_fct.fct_loadD import load_all_hist
from core_fct.fct_loadP import load_all_param
from core_fct.fct_genMC import generate_config

# ---------------- user settings ----------------
SOIL_NOX_FILE = r"F:\OSCAR-3.3\NMIP\NOX\CLASSIC_SH1_split_nc\zonal_excel\fNOx_emissions1850_2020_10reg.nc"
SAVE_DIR      = r"F:\OSCAR-3.3\NMIP\NOX\region_try"
os.makedirs(SAVE_DIR, exist_ok=True)

mod_region = 'AR6_10reg'
YEARRANGE   = slice(1850, 2018)

# ==========================================================
# 1. Load OSCAR parameters & drivers
# ==========================================================
print("Loading OSCAR full drivers (For0)...")
Par0 = load_all_param(mod_region)
For0 = load_all_hist(mod_region)

Par_mc = generate_config(Par0, 300)
Par_av = Par_mc.mean("config")

# pick first dataset along data_* dims
def pick_first(ds, dim):
    vals = list(ds[dim].values)
    return ds.sel({dim: vals[0]}, drop=True)

For_bg = For0.copy(deep=True)
for d in [x for x in For_bg.dims if "data_" in x]:
    For_bg = pick_first(For_bg, d)

For_bg = For_bg.sel(year=YEARRANGE).fillna(0)

# land cover fixes
if "d_Agross" in For_bg:
    For_bg = For_bg.rename({"d_Agross": "d_Acover"})
if "d_Anet" in For_bg:
    try: For_bg = For_bg.drop("d_Anet")
    except: pass
if "Aland_0" in For_bg:
    Par_av["Aland_0"] = For_bg["Aland_0"]
    For_bg = For_bg.drop("Aland_0")

# ==========================================================
# 2. Soil NOx (regional)
# ==========================================================
ds_soil = xr.open_dataset(SOIL_NOX_FILE)
soil_nox = ds_soil["E_NOX"].reindex(year=For_bg.year, fill_value=0)

regions = soil_nox["reg_land"].values
n_region = len(regions)
print(f"\nTotal regions = {n_region}")

# ==========================================================
# 3. Prepare output dataset
# ==========================================================
years = For_bg["year"].values
ds_out = xr.Dataset(coords={"year": years, "reg_land": regions})

RF_terms = ["RF_NO3", "RF_CH4", "RF_O3t", "RF_CO2", "RF_warm"]

# store ΔRF
for v in RF_terms:
    ds_out[f"d{v}"] = (("year", "reg_land"),
                       np.full((len(years), n_region), np.nan))

# store ΔT
for v in RF_terms:
    ds_out[f"dT_{v}"] = (("year", "reg_land"),
                         np.full((len(years), n_region), np.nan))

# ==========================================================
# 4. Loop over regions
# ==========================================================
print("\n===== Starting regional attribution experiments =====")

for r in regions:
    print(f"\n--- Region {r} ---")

    # ------ PI ------
    For_PI = For_bg.copy(deep=True)
    E0 = xr.zeros_like(soil_nox)
    E0.loc[:, r] = soil_nox.sel(year=1850).sel(reg_land=r)
    For_PI["E_NOX"] = E0

    # ------ NAT ------
    For_nat = For_bg.copy(deep=True)
    E_nat = xr.zeros_like(soil_nox)
    E_nat.loc[:, r] = soil_nox.sel(reg_land=r)
    For_nat["E_NOX"] = E_nat

    # ------ OSCAR ------
    Out_PI  = OSCAR(None, Par_av, For_PI,  var_keep=RF_terms)
    Out_nat = OSCAR(None, Par_av, For_nat, var_keep=RF_terms)

    # ------ ΔRF ------
    for v in RF_terms:
        dRF = (Out_nat[v] - Out_PI[v]).values
        ds_out[f"d{v}"][:, np.where(regions==r)[0][0]] = dRF

    # ------ 两箱模型计算 ΔT ------
    lambda_ = float(Par_av.get('lambda_', 0.8))
    tau_TG  = float(Par_av.get('tau_TG', 8.0))
    tau_TD  = float(Par_av.get('tau_TD', 409.0))
    theta   = float(Par_av.get('theta', 0.185))

    def two_box(dRF):
        ny = len(dRF)
        Tg = np.zeros(ny)
        Td = np.zeros(ny)
        dt = 1.0
        for i in range(1, ny):
            RF = float(dRF[i])
            a11 = 1 + dt/tau_TG + dt*theta/tau_TG
            a12 = -dt*theta/tau_TG
            a21 = -dt*theta/tau_TD
            a22 = 1 + dt/tau_TD + dt*theta/tau_TD
            b1 = Tg[i-1] + dt*(lambda_/tau_TG)*RF
            b2 = Td[i-1]
            det = a11*a22 - a12*a21
            Tg[i] = (b1*a22 - a12*b2)/det
            Td[i] = (a11*b2 - b1*a21)/det
        return Tg

    # apply for each RF component
    col = np.where(regions==r)[0][0]
    for v in RF_terms:
        Tg = two_box(ds_out[f"d{v}"][:, col].values)
        ds_out[f"dT_{v}"][:, col] = Tg

# ==========================================================
# 5. Save output
# ==========================================================
outfile = os.path.join(SAVE_DIR, "regional_NOx_RF_T_CLASSIC1850_1853.nc")
ds_out.to_netcdf(outfile)
print("\nSaved:", outfile)
print("DONE.")
