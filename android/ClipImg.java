// ClipImg —— 在手机上以 shell 身份设置“图片剪贴板”（scrcpy 只能同步文字）。
// 用法（手机端）：
//   CLASSPATH=/data/local/tmp/clipimg.dex app_process / ClipImg set content://media/external/images/media/123 image/png
//   CLASSPATH=/data/local/tmp/clipimg.dex app_process / ClipImg get
// 全部通过反射调用系统 API，所以用普通 JDK + d8 即可编译，不需要 Android SDK。
import java.lang.reflect.Method;

public class ClipImg {
    static final String PKG = "com.android.shell";

    public static void main(String[] args) throws Exception {
        if (args.length < 1) { System.out.println("ERR usage: set <uri> [mime] | get"); System.exit(2); }
        Object clipboard = getClipboard();
        if ("set".equals(args[0])) {
            if (args.length < 2) { System.out.println("ERR missing uri"); System.exit(2); }
            String mime = args.length > 2 ? args[2] : "image/*";
            Object clip = makeClip(args[1], mime);
            callSet(clipboard, clip);
            System.out.println("OK set " + args[1] + " " + mime);
        } else if ("get".equals(args[0])) {
            Object clip = callGet(clipboard);
            if (clip == null) { System.out.println("CLIP null"); return; }
            Class<?> cd = Class.forName("android.content.ClipData");
            Object desc = cd.getMethod("getDescription").invoke(clip);
            int n = (Integer) cd.getMethod("getItemCount").invoke(clip);
            System.out.println("CLIP desc=" + desc + " items=" + n);
            for (int i = 0; i < n; i++) {
                Object item = cd.getMethod("getItemAt", int.class).invoke(clip, i);
                Class<?> it = item.getClass();
                System.out.println("ITEM uri=" + it.getMethod("getUri").invoke(item) + " text=" + it.getMethod("getText").invoke(item));
            }
        } else {
            System.out.println("ERR unknown mode"); System.exit(2);
        }
    }

    static Object getClipboard() throws Exception {
        Class<?> sm = Class.forName("android.os.ServiceManager");
        Object binder = sm.getMethod("getService", String.class).invoke(null, "clipboard");
        Class<?> stub = Class.forName("android.content.IClipboard$Stub");
        Class<?> ibinder = Class.forName("android.os.IBinder");
        return stub.getMethod("asInterface", ibinder).invoke(null, binder);
    }

    static Object makeClip(String uriText, String mime) throws Exception {
        Class<?> uriC = Class.forName("android.net.Uri");
        Object uri = uriC.getMethod("parse", String.class).invoke(null, uriText);
        Class<?> descC = Class.forName("android.content.ClipDescription");
        Object desc = descC.getConstructor(CharSequence.class, String[].class).newInstance("image", new String[]{mime});
        Class<?> itemC = Class.forName("android.content.ClipData$Item");
        Object item = itemC.getConstructor(uriC).newInstance(uri);
        Class<?> cd = Class.forName("android.content.ClipData");
        return cd.getConstructor(descC, itemC).newInstance(desc, item);
    }

    // 各 Android 版本 IClipboard.setPrimaryClip 的签名不同，逐个尝试
    static void callSet(Object cb, Object clip) throws Exception {
        Exception last = null;
        for (Method m : cb.getClass().getMethods()) {
            if (!m.getName().equals("setPrimaryClip")) continue;
            Class<?>[] p = m.getParameterTypes();
            Object[] a = new Object[p.length];
            a[0] = clip;
            int strings = 0;
            for (int i = 1; i < p.length; i++) {
                if (p[i] == String.class) a[i] = (strings++ == 0) ? PKG : null;   // callingPackage, attributionTag
                else if (p[i] == int.class) a[i] = 0;                           // userId / deviceId
                else a[i] = null;
            }
            try { m.invoke(cb, a); return; }
            catch (Exception e) { last = e; }
        }
        throw last != null ? last : new Exception("setPrimaryClip not found");
    }

    static Object callGet(Object cb) throws Exception {
        Exception last = null;
        for (Method m : cb.getClass().getMethods()) {
            if (!m.getName().equals("getPrimaryClip")) continue;
            Class<?>[] p = m.getParameterTypes();
            Object[] a = new Object[p.length];
            int strings = 0;
            for (int i = 0; i < p.length; i++) {
                if (p[i] == String.class) a[i] = (strings++ == 0) ? PKG : null;
                else if (p[i] == int.class) a[i] = 0;
                else a[i] = null;
            }
            try { return m.invoke(cb, a); }
            catch (Exception e) { last = e; }
        }
        throw last != null ? last : new Exception("getPrimaryClip not found");
    }
}
