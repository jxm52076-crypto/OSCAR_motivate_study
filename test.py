# ===== clean_twoBox_multiRF_attribution.py =====
import xarray as xr
import numpy as np
import os
import matplotlib.pyplot as plt

from core_fct.mod_process import OSCAR
from core_fct.fct_loadD import load_all_hist
from core_fct.fct_loadP import load_all_param
from core_fct.fct_genMC import generate_config

# ---------------- user settings ----------------
SOIL_NOX_FILE = r"F:\OSCAR-3.3\NMIP\NOX\ORCHIDEE_SH1_fNOx_split_yearly\zonal_excel\fNOx_emissions1850_2010.nc"
DATA_NAME = "ORCHIDEE"
SAVE_DIR = r"F:\OSCAR-3.3\NMIP\NOX\results_twoBox"
os.makedirs(SAVE_DIR, exist_ok=True)

mod_region = 'AR6_5reg'
YEARRANGE = slice(1850, 1855)
# ------------------------------------------------

# ========== 1. 参数与驱动 ==========
print("Load parameters & drivers...")
Par0 = load_all_param(mod_region)
For0 = load_all_hist(mod_region)

Par_mc = generate_config(Par0, 1000)
Par_av = Par_mc.mean('config')

# Best guess drivers
data_bg = ['CEDS','PRIMAP','LUH2','AR5']
For_bg = For0.copy(deep=True)
for d in [dim for dim in For_bg.dims if 'data_' in dim]:
    valid = [v for v in data_bg if v in list(For_bg[d].values)]
    if valid:
        For_bg = For_bg.sel({d: valid[0]}, drop=True)

For_bg['E_CH4'] = For0['E_CH4'].sel(data_E_CH4='PRIMAP', drop=True)
For_bg = For_bg.sel(year=YEARRANGE).fillna(0)

if 'd_Agross' in For_bg:
    For_bg = For_bg.rename({'d_Agross':'d_Acover'})
if 'd_Anet' in For_bg:
    try:
        For_bg = For_bg.drop('d_Anet')
    except:
        pass
if 'Aland_0' in For_bg:
    Par_av['Aland_0'] = For_bg.Aland_0
    For_bg = For_bg.drop('Aland_0')

# ========== 2. Soil NOx ==========
ds_soil = xr.open_dataset(SOIL_NOX_FILE)
soil_nox = ds_soil['E_NOX'].reindex(year=For_bg.year, fill_value=0)

# ========== 3. 构建 PI & NAT ==========
For_PI = For_bg.copy()
soil_1850 = soil_nox.sel(year=1850)
For_PI['E_NOX'] = xr.broadcast(soil_1850, For_PI['E_NOX'])[0]

For_nat = For_bg.copy()
For_nat['E_NOX'] = soil_nox

# ========== 4. OSCAR 输出 ==========
def run_oscar(ds):
    var_keep = [
    'D_HONO',
    'f_kOH',
    'D_CH4',
    'RF_CH4',
    'D_Tg',
    'RF_NO3',
    'RF_O3t',
    'RF_CO2',
    'RF_N2O',
    'RF_warm'
    ]

    return OSCAR(None, Par_av, ds, var_keep=var_keep)

print("Running PI...")
Out_PI = run_oscar(For_PI)
print("Running NAT...")
Out_nat = run_oscar(For_nat)

# ========== 5. Helper ==========
def safe(ds, names):
    for n in names:
        if n in ds:
            return ds[n]
    return None

def diff_or_nan(a, b, ny):
    if a is None or b is None:
        return np.full(ny, np.nan)
    return np.array(b - a)

years = np.array(Out_nat['year'])
ny = len(years)

# ========== new_add 验证 HONO 添加结果 (新加部分) ==========
print("\n" + "="*30)
print(">>> HONO MODULE VERIFICATION <<<")

# 检查变量是否存在
if 'M_HONO' in Out_nat:
    hono = Out_nat['M_HONO']
    prod = Out_nat['P_HONO']
    # 聚合所有非时间维度，得到全球总量
    spatial_dims = [dim for dim in hono.dims if dim != 'year']
    if spatial_dims:
        hono = hono.sum(spatial_dims, min_count=1)
        prod = prod.sum(spatial_dims, min_count=1)
    hono_data = hono.values  # (year,) 维度
    prod_data = prod.values
    
    # 1. 检查是否全为 0 或 NaN
    if np.all(hono_data == 0) or np.all(np.isnan(hono_data)):
        print("[WARNING] M_HONO 存在，但数值全为 0 或 NaN！请检查 mod_process 公式或参数。")
    else:
        print("[SUCCESS] M_HONO 计算成功！")
        print(f"  - Data Shape: {hono_data.shape}")
        print(f"  - First year ({int(years[0])}) value: {float(hono_data[0]):.4e}")
        print(f"  - Last year  ({int(years[-1])}) value: {float(hono_data[-1]):.4e}")
        print(f"  - Mean value: {np.nanmean(hono_data):.4e}")
        
        # 简单对比：生成速率 vs 浓度
        print(f"  - Mean Production (P_HONO): {np.nanmean(prod_data):.4e}")
else:
    print("[ERROR] M_HONO 未在输出结果中找到。请检查 mod_process.py 是否保存，以及变量名是否拼写正确。")

print("="*30 + "\n")

# ========== 6. ΔRF ==========
RF_names = {
    'NO3': ['RF_NO3'],
    'CO2': ['RF_CO2'],
    'CH4': ['RF_CH4'],
    'O3t': ['RF_O3t'],
    'warm': ['RF_warm']
}

RF_PI  = {k: safe(Out_PI, v) for k,v in RF_names.items()}
RF_NAT = {k: safe(Out_nat,v) for k,v in RF_names.items()}

dRF = {k: diff_or_nan(RF_PI[k], RF_NAT[k], ny) for k in RF_names}

# ========== 7. Two-box transient climate response ==========
lambda_ = float(Par_av.get('lambda_', 0.8))
tau_TG  = float(Par_av.get('tau_TG', 8.0))
tau_TD  = float(Par_av.get('tau_TD', 409.0))
theta   = float(Par_av.get('theta', 0.185))

print(f"Using climate parameters: lambda={lambda_}, tau_TG={tau_TG}, tau_TD={tau_TD}, theta={theta}")

def two_box(dRF):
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

dT_transient = {k: two_box(v) for k,v in dRF.items()}

# ========== 8. 保存结果（包含诊断变量） ==========
ds_out = xr.Dataset({'year': ('year', years)})

# 原有：RF 差分 & 温度
for key in dRF:
    ds_out[f'dRF_{key}'] = ('year', dRF[key])
    ds_out[f'dT_{key}']  = ('year', dT_transient[key])

# 新增：直接保存 NAT 情景下的关键诊断变量
for var in ['f_kOH', 'D_CH4', 'RF_CH4', 'D_Tg']:
    if var in Out_nat:
        ds_out[var] = Out_nat[var]

outfile = os.path.join(SAVE_DIR, f"{DATA_NAME}_twoBox_RF_T.nc")
ds_out.to_netcdf(outfile)
print("Saved (with diagnostics):", outfile)


# ========== 9. Plot ==========
# 把 figsize 改大一点，增加一个子图
plt.figure(figsize=(12, 15)) 

# ... (原有的 RF plot 代码保持不变) ...
plt.subplot(3, 1, 1)
for key in ['CO2','CH4','NO3','O3t','warm']:
    plt.plot(years, dRF[key], label=f"ΔRF_{key}")
plt.axhline(0, color='k', ls='--')
plt.legend(); plt.grid(); plt.ylabel("W/m2")
plt.title("ΔRF (Nat - PI)")

# ... (原有的 Temperature plot 代码保持不变) ...
plt.subplot(3, 1, 2)
for key in ['CO2','CH4','NO3','O3t','warm']:
    plt.plot(years, dT_transient[key], label=f"ΔT_{key} (two-box)")
plt.axhline(0, color='k', ls='--')
plt.legend(); plt.grid(); plt.ylabel("K")
plt.title("ΔT transient response")

# --- 新增：HONO 验证图 ---
plt.subplot(3, 1, 3)
if 'M_HONO' in Out_nat:
    hono_global = Out_nat['M_HONO']
    prod_global = Out_nat['P_HONO']
    spatial_dims = [dim for dim in hono_global.dims if dim != 'year']
    if spatial_dims:
        hono_global = hono_global.sum(spatial_dims, min_count=1)
        prod_global = prod_global.sum(spatial_dims, min_count=1)
    # 画出 Natural scenario 下的 HONO（全球总量）
    plt.plot(years, hono_global, label='M_HONO (Nat, global)', color='purple')
    # 如需对比生成速率，可取消下行注释
    # plt.plot(years, prod_global, label='P_HONO (Nat, global)', color='orange', linestyle='--')
    plt.legend()
    plt.grid()
    plt.ylabel("HONO Mass (TgN)") # 注意单位
    plt.title("HONO Variable Verification (Global)")
else:
    plt.text(0.5, 0.5, "M_HONO not found", ha='center')

plt.tight_layout()
plt.savefig(os.path.join(SAVE_DIR, f"{DATA_NAME}_twoBox_plot_HONO_Check.png"), dpi=300)