//! Reports the current default audio output so the UI can suggest a matching
//! headphone correction profile. Detection is best-effort: wired headphones
//! on an analog jack often appear only as a generic output, and Windows does
//! not expose a friendly endpoint name without a full Core Audio (MMDevice)
//! implementation, so the UI always keeps a manual picker as well.

#[derive(Debug, Clone)]
pub struct OutputDevice {
    pub name: String,
    pub id: Option<String>,
}

pub fn default_output_device() -> Option<OutputDevice> {
    platform::default_output_device()
}

#[cfg(target_os = "macos")]
mod platform {
    use super::OutputDevice;
    use std::ffi::{c_void, CStr};
    use std::os::raw::{c_char, c_long};

    type OSStatus = i32;
    type AudioObjectID = u32;
    type CFStringRef = *const c_void;

    #[repr(C)]
    struct AudioObjectPropertyAddress {
        selector: u32,
        scope: u32,
        element: u32,
    }

    const SYSTEM_OBJECT: AudioObjectID = 1;
    const DEFAULT_OUTPUT_DEVICE: u32 = 0x644F_7574; // 'dOut'
    const DEVICE_NAME: u32 = 0x6C6E_616D; // 'lnam'
    const DEVICE_UID: u32 = 0x7569_6420; // 'uid '
    const GLOBAL_SCOPE: u32 = 0x676C_6F62; // 'glob'
    const MAIN_ELEMENT: u32 = 0;
    const CF_STRING_ENCODING_UTF8: u32 = 0x0800_0100;
    const MAX_NAME_BYTES: usize = 512;

    #[link(name = "CoreAudio", kind = "framework")]
    extern "C" {
        fn AudioObjectGetPropertyData(
            object_id: AudioObjectID,
            address: *const AudioObjectPropertyAddress,
            qualifier_data_size: u32,
            qualifier_data: *const c_void,
            data_size: *mut u32,
            data: *mut c_void,
        ) -> OSStatus;
    }

    #[link(name = "CoreFoundation", kind = "framework")]
    extern "C" {
        fn CFStringGetCString(
            string: CFStringRef,
            buffer: *mut c_char,
            buffer_size: c_long,
            encoding: u32,
        ) -> u8;
        fn CFRelease(value: *const c_void);
    }

    fn read_string(object: AudioObjectID, selector: u32) -> Option<String> {
        let address = AudioObjectPropertyAddress {
            selector,
            scope: GLOBAL_SCOPE,
            element: MAIN_ELEMENT,
        };
        let mut string: CFStringRef = std::ptr::null();
        let mut size = std::mem::size_of::<CFStringRef>() as u32;
        let status = unsafe {
            AudioObjectGetPropertyData(
                object,
                &address,
                0,
                std::ptr::null(),
                &mut size,
                &mut string as *mut CFStringRef as *mut c_void,
            )
        };
        if status != 0 || string.is_null() {
            return None;
        }
        let mut buffer = [0 as c_char; MAX_NAME_BYTES];
        let copied = unsafe {
            CFStringGetCString(
                string,
                buffer.as_mut_ptr(),
                MAX_NAME_BYTES as c_long,
                CF_STRING_ENCODING_UTF8,
            )
        };
        unsafe { CFRelease(string) };
        if copied == 0 {
            return None;
        }
        let value = unsafe { CStr::from_ptr(buffer.as_ptr()) }
            .to_string_lossy()
            .trim()
            .to_string();
        if value.is_empty() {
            None
        } else {
            Some(value)
        }
    }

    pub fn default_output_device() -> Option<OutputDevice> {
        let address = AudioObjectPropertyAddress {
            selector: DEFAULT_OUTPUT_DEVICE,
            scope: GLOBAL_SCOPE,
            element: MAIN_ELEMENT,
        };
        let mut device_id: AudioObjectID = 0;
        let mut size = std::mem::size_of::<AudioObjectID>() as u32;
        let status = unsafe {
            AudioObjectGetPropertyData(
                SYSTEM_OBJECT,
                &address,
                0,
                std::ptr::null(),
                &mut size,
                &mut device_id as *mut AudioObjectID as *mut c_void,
            )
        };
        if status != 0 || device_id == 0 {
            return None;
        }
        let name = read_string(device_id, DEVICE_NAME)?;
        let id = read_string(device_id, DEVICE_UID);
        Some(OutputDevice { name, id })
    }
}

#[cfg(target_os = "linux")]
mod platform {
    use super::OutputDevice;
    use std::process::Command;

    fn output(command: &str, args: &[&str]) -> Option<String> {
        let result = Command::new(command).args(args).output().ok()?;
        if !result.status.success() {
            return None;
        }
        Some(String::from_utf8_lossy(&result.stdout).trim().to_string())
    }

    fn from_pactl() -> Option<OutputDevice> {
        // PulseAudio/PipeWire's compatibility layer exposes a friendly
        // Description next to the internal sink Name.
        let sink = output("pactl", &["get-default-sink"])?;
        if sink.is_empty() {
            return None;
        }
        let listing = output("pactl", &["list", "sinks"])?;
        let mut current_name: Option<String> = None;
        for line in listing.lines() {
            let trimmed = line.trim();
            if let Some(rest) = trimmed.strip_prefix("Name:") {
                current_name = Some(rest.trim().to_string());
            } else if let Some(rest) = trimmed.strip_prefix("Description:") {
                if current_name.as_deref() == Some(sink.as_str()) {
                    let description = rest.trim().to_string();
                    if !description.is_empty() {
                        return Some(OutputDevice {
                            name: description,
                            id: Some(sink),
                        });
                    }
                }
            }
        }
        Some(OutputDevice {
            name: sink.clone(),
            id: Some(sink),
        })
    }

    fn from_wpctl() -> Option<OutputDevice> {
        // WirePlumber ships with PipeWire on most modern desktops, so it also
        // covers systems without pulseaudio-utils installed.
        let listing = output("wpctl", &["inspect", "@DEFAULT_AUDIO_SINK@"])?;
        let mut name: Option<String> = None;
        let mut description: Option<String> = None;
        for line in listing.lines() {
            let Some((key, value)) = line.split_once('=') else {
                continue;
            };
            let value = value.trim().trim_matches('"').to_string();
            if value.is_empty() {
                continue;
            }
            match key.trim() {
                "node.name" => name = Some(value),
                "node.description" | "node.nick" => {
                    if description.is_none() {
                        description = Some(value);
                    }
                }
                _ => {}
            }
        }
        let id = name.clone();
        let display = description.or(name)?;
        Some(OutputDevice { name: display, id })
    }

    pub fn default_output_device() -> Option<OutputDevice> {
        from_pactl().or_else(from_wpctl)
    }
}

#[cfg(target_os = "windows")]
mod platform {
    use super::OutputDevice;
    use windows::core::PWSTR;
    use windows::Win32::Devices::FunctionDiscovery::PKEY_Device_FriendlyName;
    use windows::Win32::Media::Audio::{
        eConsole, eRender, IMMDeviceEnumerator, MMDeviceEnumerator,
    };
    use windows::Win32::System::Com::StructuredStorage::{
        PropVariantClear, PropVariantToStringAlloc,
    };
    use windows::Win32::System::Com::{
        CoCreateInstance, CoInitializeEx, CoTaskMemFree, CoUninitialize, CLSCTX_ALL,
        COINIT_MULTITHREADED, STGM_READ,
    };

    fn take_string(pointer: PWSTR) -> Option<String> {
        if pointer.is_null() {
            return None;
        }
        let value = unsafe { pointer.to_string() }.ok()?.trim().to_string();
        unsafe { CoTaskMemFree(Some(pointer.0 as *const std::ffi::c_void)) };
        if value.is_empty() {
            None
        } else {
            Some(value)
        }
    }

    pub fn default_output_device() -> Option<OutputDevice> {
        let com_initialized = unsafe { CoInitializeEx(None, COINIT_MULTITHREADED).is_ok() };
        let device = unsafe {
            let result = (|| -> Option<OutputDevice> {
                let enumerator: IMMDeviceEnumerator =
                    CoCreateInstance(&MMDeviceEnumerator, None, CLSCTX_ALL).ok()?;
                let endpoint = enumerator.GetDefaultAudioEndpoint(eRender, eConsole).ok()?;
                let store = endpoint.OpenPropertyStore(STGM_READ).ok()?;
                let mut value = store.GetValue(&PKEY_Device_FriendlyName).ok()?;
                let name = PropVariantToStringAlloc(&value).ok().and_then(take_string);
                let _ = PropVariantClear(&mut value);
                let name = name?;
                let id = endpoint.GetId().ok().and_then(take_string);
                Some(OutputDevice { name, id })
            })();
            result
        };
        if com_initialized {
            unsafe { CoUninitialize() };
        }
        device
    }
}

#[cfg(not(any(target_os = "macos", target_os = "linux", target_os = "windows")))]
mod platform {
    use super::OutputDevice;

    pub fn default_output_device() -> Option<OutputDevice> {
        None
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn output_device_name_is_trimmed_when_available() {
        if let Some(device) = default_output_device() {
            assert!(!device.name.trim().is_empty());
            assert_eq!(device.name, device.name.trim());
        }
    }
}
