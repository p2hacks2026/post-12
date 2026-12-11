#import <AVFoundation/AVFoundation.h>
#import <Foundation/Foundation.h>
#import <stdlib.h>
#import <string.h>

extern "C" {

bool ANiAudioRoute_SetForceSpeaker(bool forceSpeaker) {
    AVAudioSession *session = [AVAudioSession sharedInstance];
    NSError *error = nil;

    AVAudioSessionCategoryOptions options =
        AVAudioSessionCategoryOptionAllowBluetooth |
        AVAudioSessionCategoryOptionAllowBluetoothA2DP;
    if (forceSpeaker) {
        options |= AVAudioSessionCategoryOptionDefaultToSpeaker;
    }

    [session setCategory:AVAudioSessionCategoryPlayAndRecord
             withOptions:options
                   error:&error];
    if (error != nil) {
        NSLog(@"[ANi][AudioRoute] setCategory failed: %@", error);
        return false;
    }

    AVAudioSessionPortOverride port = forceSpeaker
        ? AVAudioSessionPortOverrideSpeaker
        : AVAudioSessionPortOverrideNone;
    BOOL ok = [session overrideOutputAudioPort:port error:&error];
    if (!ok || error != nil) {
        NSLog(@"[ANi][AudioRoute] overrideOutputAudioPort failed: %@", error);
        return false;
    }

    [session setActive:YES error:nil];
    return true;
}

const char* ANiAudioRoute_GetCurrentOutputName() {
    AVAudioSession *session = [AVAudioSession sharedInstance];
    AVAudioSessionRouteDescription *route = session.currentRoute;
    NSString *name = @"Unknown";
    if (route != nil && route.outputs.count > 0) {
        AVAudioSessionPortDescription *outPort = route.outputs.firstObject;
        if (outPort.portName != nil && outPort.portName.length > 0) {
            name = outPort.portName;
        } else if (outPort.portType != nil) {
            name = outPort.portType;
        }
    }

    const char *utf8 = [name UTF8String];
    if (utf8 == NULL) return NULL;
    char *copy = (char *)malloc(strlen(utf8) + 1);
    if (copy != NULL) {
        strcpy(copy, utf8);
    }
    return copy;
}

} // extern "C"
