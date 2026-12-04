#if ECHO_ANSIGHT
    import Ansight
    import AnsightCore
    import Foundation

    struct EchoRemoteTool: AnsightJSONTool {
        let descriptor: AnsightToolDescriptor
        let allowedArguments: Set<String>
        let operation: @Sendable ([String: String]) throws -> AnsightCore.JSONValue

        func execute(arguments: [String: AnsightCore.JSONValue]) throws -> AnsightToolExecutionResult {
            guard Set(arguments.keys).isSubset(of: allowedArguments)
            else {
                return .failure(
                    "Unknown argument or argument longer than 1024 characters.", errorCode: "invalid_arguments")
            }
            var strings: [String: String] = [:]
            for (key, value) in arguments {
                guard case .string(let text) = value, text.count <= 1024 else {
                    return .failure(
                        "Arguments must be strings of at most 1024 characters.", errorCode: "invalid_arguments")
                }
                strings[key] = text
            }
            do { return .success(try operation(strings)) } catch {
                return .failure(error.localizedDescription, errorCode: "echo_diagnostics_failed")
            }
        }
    }
#endif
