import AVFoundation

final class PhotoCaptureDelegate: NSObject, AVCapturePhotoCaptureDelegate {
    private let completion: (Result<Data, Error>) -> Void
    private var data: Data?
    private var processingError: Error?

    init(completion: @escaping (Result<Data, Error>) -> Void) { self.completion = completion }

    func photoOutput(_ output: AVCapturePhotoOutput, didFinishProcessingPhoto photo: AVCapturePhoto, error: Error?) {
        processingError = error
        if error == nil { data = photo.fileDataRepresentation() }
    }

    func photoOutput(
        _ output: AVCapturePhotoOutput, didFinishCaptureFor resolvedSettings: AVCaptureResolvedPhotoSettings,
        error: Error?
    ) {
        if let failure = error ?? processingError {
            completion(.failure(failure))
        } else if let data {
            completion(.success(data))
        } else {
            completion(
                .failure(
                    NSError(
                        domain: "EchoCamera", code: 1,
                        userInfo: [NSLocalizedDescriptionKey: "The camera did not return a photograph."])))
        }
    }
}
