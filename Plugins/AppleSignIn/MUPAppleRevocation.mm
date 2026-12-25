// Revokes the "Sign in with Apple" access of the current Firebase user. Called by AppleSignInClient.RevokeAsync.

#import <Foundation/Foundation.h>

typedef void (*MUPRevocationCallback)(const char *error);

// The two methods of FirebaseAuth used here. Declared by hand: including its Swift header would tie the build to the
// way the Firebase pods are linked.
@protocol MUPFirebaseAuth <NSObject>
+ (id<MUPFirebaseAuth>)auth;
- (void)revokeTokenWithAuthorizationCode:(NSString *)authorizationCode
                              completion:(void (^)(NSError *error))completion;
@end

extern "C" void MUP_RevokeAppleAccess(const char *authorizationCode, MUPRevocationCallback callback) {
  Class<MUPFirebaseAuth> authClass = (Class<MUPFirebaseAuth>)NSClassFromString(@"FIRAuth");
  id<MUPFirebaseAuth> auth = [authClass auth];
  if (auth == nil) {
    callback("FirebaseAuth was not found in the app.");
    return;
  }

  // Firebase calls back on the main thread.
  [auth revokeTokenWithAuthorizationCode:[NSString stringWithUTF8String:authorizationCode]
                              completion:^(NSError *error) {
                                callback(error == nil ? NULL : error.localizedDescription.UTF8String);
                              }];
}
