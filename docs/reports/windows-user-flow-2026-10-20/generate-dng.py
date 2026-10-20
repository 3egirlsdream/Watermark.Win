from pathlib import Path
import numpy as np
from PIL import Image,TiffImagePlugin
r=Path(r'C:\Users\jiangxinji\AppData\Local\Temp\WatermarkUserFlowAudit20261020\fixtures')
a=np.asarray(Image.open(r/'qa-grid.png')).astype(np.float64)/255
linear=np.where(a<=.04045,a/12.92,((a+.055)/1.055)**2.4);cfa=np.empty((400,600),np.uint16)
for dy,dx,c in [(0,0,0),(0,1,1),(1,0,1),(1,1,2)]:cfa[dy::2,dx::2]=(linear[dy::2,dx::2,c]*4095).astype(np.uint16)
ifd=TiffImagePlugin.ImageFileDirectory_v2()
for k,v in {262:32803,271:'Watermark QA',272:'Synthetic DNG',274:1,33421:(2,2),33422:bytes([0,1,1,2]),50706:bytes([1,4,0,0]),50707:bytes([1,1,0,0]),50708:'Watermark QA Synthetic DNG',50710:bytes([0,1,2]),50711:1,50713:(1,1),50714:0,50717:4095,50778:21}.items():ifd[k]=v
ifd.tagtype[33421]=3;ifd.tagtype[50713]=3
mat=np.linalg.inv(np.array([[.4124564,.3575761,.1804375],[.2126729,.7151522,.0721750],[.0193339,.1191920,.9503041]]))
ifd[50721]=tuple(TiffImagePlugin.IFDRational(round(float(v)*100000),100000) for v in mat.reshape(-1));ifd.tagtype[50721]=10
ifd[50728]=tuple(TiffImagePlugin.IFDRational(1,1) for _ in range(3));ifd.tagtype[50728]=5
Image.fromarray(cfa).save(r/'qa-bayer-srgb.dng',format='TIFF',tiffinfo=ifd,compression='raw');print('Corrected synthetic DNG XYZ-to-camera matrix')
