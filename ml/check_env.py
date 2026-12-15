import torch
import torchvision
import ultralytics

cuda_avaible = torch.cuda.is_available()

print(
    f"{torch.__version__} | {torchvision.__version__} | {ultralytics.__version__} | {torch.version.cuda} | {cuda_avaible} "
)

if cuda_avaible:
    cuda_device = torch.cuda.get_device_name(0)
    mem_gb = torch.cuda.get_device_properties(0).total_memory / 1024**3
    print(f"{cuda_device}")
    print(f"{mem_gb:.2f} GB")
else:
    print("Device is not active")
