#import <Foundation/Foundation.h>
#import <IOKit/ps/IOPowerSources.h>
#import <IOKit/ps/IOPSKeys.h>
#import <IOKit/pwr_mgt/IOPM.h>
#import <IOKit/pwr_mgt/IOPMLib.h>

// Keep the layout in sync with MacPowerReading. A missing limit is not 100%.
typedef struct {
    int32_t source, battery, percent, current, adapterWatts;
    int32_t lowPower, thermal, speedLimit, schedulerLimit, availableCpus, totalCpus;
} EchoPowerReading;

static void readBattery(EchoPowerReading *reading)
{
    id snapshot = CFBridgingRelease(IOPSCopyPowerSourcesInfo());
    if (!snapshot) return;
    CFTypeRef info = (__bridge CFTypeRef)snapshot;
    NSString *source = (__bridge NSString *)IOPSGetProvidingPowerSourceType(info);
    if ([source isEqualToString:@kIOPSACPowerValue]) reading->source = 1;
    if ([source isEqualToString:@kIOPSBatteryPowerValue]) reading->source = 2;
    if ([source isEqualToString:@kIOPMUPSPowerKey]) reading->source = 3;

    NSArray *sources = CFBridgingRelease(IOPSCopyPowerSourcesList(info));
    for (id item in sources) {
        NSDictionary *battery = (__bridge NSDictionary *)IOPSGetPowerSourceDescription(info, (__bridge CFTypeRef)item);
        if (![battery[@kIOPSTypeKey] isEqual:@kIOPSInternalBatteryType]) continue;
        if ([battery[@kIOPSIsPresentKey] isEqual:@NO]) continue;
        NSNumber *capacity = battery[@kIOPSCurrentCapacityKey];
        double max = [battery[@kIOPSMaxCapacityKey] doubleValue];
        if (capacity && max > 0) reading->percent = (int32_t)round(100 * capacity.doubleValue / max);
        NSNumber *current = battery[@kIOPSCurrentKey];
        if (current) reading->current = current.intValue;
        if ([battery[@kIOPSIsChargingKey] boolValue]) reading->battery = 1;
        else if (current.intValue < 0 || [battery[@kIOPSPowerSourceStateKey] isEqual:@kIOPSBatteryPowerValue]) reading->battery = 2;
        else if ([battery[@kIOPSIsChargedKey] boolValue]) reading->battery = 3;
        else if (battery[@kIOPSIsChargingKey]) reading->battery = 4;
        break;
    }

    NSDictionary *adapter = CFBridgingRelease(IOPSCopyExternalPowerAdapterDetails());
    if (adapter[@kIOPSPowerAdapterWattsKey]) reading->adapterWatts = [adapter[@kIOPSPowerAdapterWattsKey] intValue];
}

void EchoReadPower(EchoPowerReading *reading)
{
    @autoreleasepool {
        *reading = (EchoPowerReading){0, 0, -1, INT32_MIN, -1, -1, -1, -1, -1, -1, -1};
        NSProcessInfo *process = NSProcessInfo.processInfo;
        reading->lowPower = process.lowPowerModeEnabled;
        reading->thermal = (int32_t)process.thermalState;
        reading->totalCpus = (int32_t)process.processorCount;
        readBattery(reading);
        CFDictionaryRef status = NULL;
        if (IOPMCopyCPUPowerStatus(&status) == kIOReturnSuccess && status) {
            NSDictionary *limits = CFBridgingRelease(status);
            NSNumber *speed = limits[@kIOPMCPUPowerLimitProcessorSpeedKey];
            NSNumber *scheduler = limits[@kIOPMCPUPowerLimitSchedulerTimeKey];
            NSNumber *available = limits[@kIOPMCPUPowerLimitProcessorCountKey];
            if (speed) reading->speedLimit = speed.intValue;
            if (scheduler) reading->schedulerLimit = scheduler.intValue;
            if (available) reading->availableCpus = available.intValue;
        }
    }
}
