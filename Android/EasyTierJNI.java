package com.easytier.jni;

public final class EasyTierJNI {
    static { System.loadLibrary("easytier_android_jni"); }
    public static native int runNetworkInstance(String config);
    public static native int deleteNetworkInstance(String name);
    public static native int setTunFd(String name,int fd);
    public static native String collectNetworkInfos(int limit);
}
