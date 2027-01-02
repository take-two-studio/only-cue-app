import SwiftUI

/// A field for the name a push sends (#954). `name` reads back cleaned, so the field keeps
/// the user's own text while they type and shows the name that will be sent afterwards.
struct MA2NameField: View {

    @Binding var name: String

    @State private var text = ""
    @FocusState private var isFocused: Bool

    var body: some View {
        TextField("MA name", text: $text)
            .labelsHidden()
            .focused($isFocused)
            .onAppear { text = name }
            // At each keystroke, because a click on Push does not end the editing.
            .onChange(of: text) { if isFocused { name = text } }
            .onChange(of: name) { if !isFocused { text = name } }
            .onChange(of: isFocused) { if !isFocused { text = name } }
            .onSubmit { text = name }
    }
}
